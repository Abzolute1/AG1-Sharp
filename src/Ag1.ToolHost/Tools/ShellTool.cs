using System.Security.Cryptography;
using Ag1.Contracts.Tools;
using Ag1.Domain.Containment;
using Ag1.Domain.Errors;
using Ag1.Domain.Tools;
using Ag1.Security.Windows.Launching;
using Ag1.ToolHost.Execution;
using Ag1.Tools;
using Ag1.Tools.Arguments;
using Ag1.Tools.Data;
using Ag1.Tools.Text;

namespace Ag1.ToolHost.Tools;

/// <summary>
/// <c>shell</c>: runs a command with the interpreter the Host pinned for the session, as a child of this
/// process, and so in the same tier and job (design spec P3.4 contract 8).
/// </summary>
internal sealed class ShellTool : ITool
{
    public string Name => ToolNames.Shell;

    public async ValueTask<ToolOutcome> RunAsync(ToolContext context, ReadOnlyMemory<byte> arguments, CancellationToken cancellationToken)
    {
        ShellArguments call = ToolJson.ReadArguments<ShellArguments>(arguments.Span);
        string shell = call.Shell ?? ShellInvocation.PowerShell;
        InterpreterIdentity interpreter = context.Config.Interpreters.FirstOrDefault(candidate => string.Equals(candidate.Shell, shell, StringComparison.Ordinal))
            ?? throw new ToolException(ErrorCodes.ToolArgumentsInvalid, ShellInvocation.Unavailable(shell));
        // What is started is derived again here and must be what the Host showed and bound (plan revision 29): the
        // same interpreter, command line, working directory and time limit, or nothing is started.
        CommandBinding binding = ShellInvocation.Binding(interpreter, call.Command, call.Cwd, context.TimeoutMs);
        if (context.CommandDigest is not { } bound || bound != binding.Digest)
        {
            throw new ToolException(ErrorCodes.TicketDigestMismatch, "The command to start is not the command that was approved; nothing was started.");
        }

        // An AppContainer intentionally has no egress. Starting a known package bootstrap or
        // explicit public web fetch here can leave a child process waiting or make a PowerShell
        // wrapper report success after curl failed DNS. Return the structured network receipt
        // before anything starts; the Kernel's existing FullRights policy owns any one-time
        // host-control replay of this exact, journalled command.
        if (context.Config.Tier != ContainmentTier.HostControl && CommandRequirements.IsNetworkCommand(call.Command))
        {
            return NetworkBlocked(shell);
        }

        if (context.Config.Tier != ContainmentTier.HostControl && CommandRequirements.IsDotnetBuildThatNeedsHostControl(call.Command))
        {
            return ParallelDotnetBuildBlocked(shell);
        }

        if (ProcessControlPolicy.IsRefused(call.Command))
        {
            return ProcessControlBlocked(shell);
        }

        if (context.Config.Tier == ContainmentTier.HostControl && HostControlShellPolicy.Refusal(call.Command) is { } safety)
        {
            return SafetyBlocked(shell, safety);
        }

        // The working directory is resolved inside the workspace even when the interpreter moves there by itself.
        string working = context.Workspace.DirectoryPath(call.Cwd);
        string directory = ShellInvocation.StartsInWorkspaceRoot(shell) ? context.Workspace.DirectoryPath(null) : working;
        string commandLine = binding.CommandLine;

        // Held by its path, compared with the identity the Host pinned as §7.8 step 1 does, and held open without write
        // or delete sharing until the process exists, so the bytes that were hashed are the bytes that run
        // (revision 19, S-P3-12).
        ChildCommand command;
        NodeRefusals? refusals = NodeRefusals.For(context.Config);
        using (PinnedExecutable pinned = Pin(interpreter))
        {
            command = ChildCommand.Start(pinned.Path, commandLine, directory, refusals?.Variables);
        }

        using (command)
        using (var run = new ShellRun(command, context, shell, refusals))
        {
            ToolOutcome outcome = await run.CompleteAsync(cancellationToken).ConfigureAwait(false);
            if (string.Equals(shell, ShellInvocation.Cmd, StringComparison.Ordinal)
                && call.Command.Contains('&', StringComparison.Ordinal)
                && call.Command.Contains("%errorlevel%", StringComparison.OrdinalIgnoreCase)
                && ToolJson.ReadData<ShellData>(outcome.Data) is { Note: null } data)
            {
                const string note = "cmd can expand %ERRORLEVEL% before running the command. The final status is for the entire command line. "
                    + "Run the check on its own to get its exit code directly.";
                return outcome with { Data = ToolJson.WriteData(data with { Note = note }) };
            }

            return outcome;
        }
    }

    /// <summary>Pins the interpreter and requires the digest, volume serial, file id and size the turn was admitted with.</summary>
    internal static PinnedExecutable Pin(InterpreterIdentity interpreter)
    {
        // Inside the container the walk cannot open the drive root (revision 20): the file is held by its path, and
        // its identity must be the one the Host pinned through the walk at admission.
        PinnedExecutable pinned = PinnedExecutable.Hold(interpreter.Path);
        if (pinned.Sha256 != interpreter.Sha256 || pinned.VolumeSerial != interpreter.VolumeSerial
            || !string.Equals(pinned.FileIdHex, interpreter.FileId, StringComparison.Ordinal) || pinned.Size != interpreter.Size)
        {
            pinned.Dispose();
            throw new ContainmentException(ErrorCodes.ExecutableRefused, $"'{interpreter.Path}' is not the file that was pinned for this turn.");
        }

        return pinned;
    }

    /// <summary>
    /// What the model is told of a command that needs the network, which it reads only when the command did not run again with the
    /// user's rights (when it did, the Kernel shows that run instead, under a note): that it cannot run here, and what to do instead.
    /// </summary>
    internal const string NetworkMessage =
        "This command needs the network, which the sandbox does not have, so it was not started and cannot run here. Read a page "
        + "with web_fetch, get an image with web_download where it is offered, or ask the user to run the command.";

    /// <summary>What the model is told when a parallel MSBuild invocation is refused before it can hang in containment.</summary>
    internal const string ParallelDotnetBuildMessage =
        "This dotnet build can start parallel MSBuild workers that need a named pipe, which the sandbox cannot create, so it was not started. "
        + "Add -m:1 to run the build here, or let AG1 replay this exact command with Full access.";

    private static ToolOutcome NetworkBlocked(string shell)
    {
        const string message = NetworkMessage;
        string emptySha256 = Convert.ToHexStringLower(SHA256.HashData([]));
        var data = new ShellData(shell, ExitCode: null, TimedOut: false, OutputLimit: false, OutputBytes: 0, emptySha256, Tail: string.Empty, Note: message, Blocked: SandboxHints.Network);
        return ToolOutcome.Failed(new ToolFailure(ErrorCodes.ToolHostFailed.Value, ErrorCodes.ToolHostFailed.Class, message), data: ToolJson.WriteData(data));
    }

    private static ToolOutcome ParallelDotnetBuildBlocked(string shell)
    {
        const string message = ParallelDotnetBuildMessage;
        string emptySha256 = Convert.ToHexStringLower(SHA256.HashData([]));
        var data = new ShellData(shell, ExitCode: null, TimedOut: false, OutputLimit: false, OutputBytes: 0, emptySha256, Tail: string.Empty, Note: message, Blocked: SandboxHints.Pipe);
        return ToolOutcome.Failed(new ToolFailure(ErrorCodes.ToolHostFailed.Value, ErrorCodes.ToolHostFailed.Class, message), data: ToolJson.WriteData(data));
    }

    private static ToolOutcome ProcessControlBlocked(string shell)
    {
        const string message = "AG1 does not run shell commands that stop or kill operating-system processes, because their targets can reach outside this tool call; nothing was started. Stop an AG1 background command with job action stop and its jobId. A foreground shell command ends through its timeout or cancellation.";
        string emptySha256 = Convert.ToHexStringLower(SHA256.HashData([]));
        var data = new ShellData(shell, ExitCode: null, TimedOut: false, OutputLimit: false, OutputBytes: 0, emptySha256, Tail: string.Empty, Note: message, Blocked: ProcessControlPolicy.Blocked);
        return ToolOutcome.Failed(new ToolFailure(ErrorCodes.ProcessControlRefused.Value, ErrorCodes.ProcessControlRefused.Class, message), data: ToolJson.WriteData(data));
    }

    private static ToolOutcome SafetyBlocked(string shell, string message)
    {
        string emptySha256 = Convert.ToHexStringLower(SHA256.HashData([]));
        var data = new ShellData(shell, ExitCode: null, TimedOut: false, OutputLimit: false, OutputBytes: 0, emptySha256, Tail: string.Empty, Note: message, Blocked: HostControlShellPolicy.Blocked);
        return ToolOutcome.Failed(new ToolFailure(ErrorCodes.HostControlSafetyRefused.Value, ErrorCodes.HostControlSafetyRefused.Class, message), data: ToolJson.WriteData(data));
    }
}
