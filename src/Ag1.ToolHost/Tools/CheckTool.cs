using Ag1.Domain.Errors;
using Ag1.Domain.Tools;
using Ag1.Security.Windows.Launching;
using Ag1.ToolHost.Execution;
using Ag1.Tools;
using Ag1.Tools.Arguments;
using Ag1.Tools.Data;

namespace Ag1.ToolHost.Tools;

/// <summary>
/// <c>check</c> (P4.4 contract 8; plan revision 40, C3): runs a verifier's program with the pinned file the Host
/// resolved inside a granted toolchain, as <c>shell</c> runs a command, in the same tier and job. The command line is
/// derived again here from the pinned files and must be the one the action digest binds, or nothing is started; every
/// pinned file is held, compared with its identity, until the process exists.
/// </summary>
internal sealed class CheckTool : ITool
{
    private const string Cmd = "cmd";

    public string Name => ToolNames.Check;

    public async ValueTask<ToolOutcome> RunAsync(ToolContext context, ReadOnlyMemory<byte> arguments, CancellationToken cancellationToken)
    {
        CheckInvocationArguments call = ToolJson.ReadArguments<CheckInvocationArguments>(arguments.Span);
        var invocation = new VerifierInvocation(call.Verifier, call.Kind, call.Program, call.Arguments, call.Cwd);
        InterpreterIdentity program = Find(context, invocation.PinnedName)
            ?? throw new ToolException(ErrorCodes.VerifierUnavailable, $"The program {call.Program} is not pinned for this session; it is in no granted toolchain.");
        InterpreterIdentity? cmd = null;
        if (invocation.ThroughCmd && (cmd = Find(context, Cmd)) is null)
        {
            throw new ToolException(ErrorCodes.VerifierUnavailable, $"The program {call.Program} runs through cmd, which is not pinned for this session.");
        }

        CommandBinding binding = invocation.Binding(program, cmd, context.TimeoutMs);
        if (context.CommandDigest is not { } bound || bound != binding.Digest)
        {
            throw new ToolException(ErrorCodes.TicketDigestMismatch, "The verifier to run is not the one that was approved; nothing was started.");
        }

        if (Strength.StrengthRun.Requested(invocation))
        {
            // The tests run in a copy of the project, unchanged and once for each small change of its sources (2026-12-10, the rigorous goal);
            // the program the command line names is held, as it is for one run, until the last has ended.
            using PinnedExecutable? held = invocation.ThroughCmd ? Pin(program) : null;
            return await Strength.StrengthRun.RunAsync(context, call, binding, cmd, cancellationToken).ConfigureAwait(false);
        }

        string directory = context.Workspace.DirectoryPath(call.Cwd);
        NodeRefusals? refusals = NodeRefusals.For(context.Config);
        ChildCommand command;
        if (TestApplications.Requested(invocation))
        {
            // The approved build, then each test application run directly, through the pinned cmd (audit 2026-12-02, W).
            InterpreterIdentity shell = Find(context, Cmd)
                ?? throw new ToolException(ErrorCodes.VerifierUnavailable, "The .NET test verifier runs its test applications through cmd, which is not pinned for this session.");
            (IReadOnlyList<string> runnable, IReadOnlyList<string> vstestOnly) = TestApplications.Find(directory);
            using PinnedExecutable started = Pin(shell);
            using PinnedExecutable dotnet = Pin(program);
            string line = "\"" + started.Path + "\" /d /s /c \"" + TestApplications.Script(dotnet.Path, invocation.Arguments, runnable, vstestOnly) + "\"";
            command = ChildCommand.Start(started.Path, line, directory, refusals?.Variables);
        }
        else
        {
            using PinnedExecutable started = Pin(binding.Interpreter);
            using PinnedExecutable? script = invocation.ThroughCmd ? Pin(program) : null;
            command = ChildCommand.Start(started.Path, binding.CommandLine, directory, refusals?.Variables);
        }

        // A refusal the preload records is told in the receipt's note, as shell tells it; a check is never run again all the same.
        using (command)
        using (var run = new ShellRun(command, context, call.Verifier, refusals))
        {
            return await run.CompleteAsync(cancellationToken).ConfigureAwait(false);
        }
    }

    private static InterpreterIdentity? Find(ToolContext context, string name) =>
        context.Config.Interpreters.FirstOrDefault(candidate => string.Equals(candidate.Shell, name, StringComparison.Ordinal));

    /// <summary>Holds a pinned file and requires the digest, volume serial, file id and size it was pinned with.</summary>
    internal static PinnedExecutable Pin(InterpreterIdentity identity)
    {
        PinnedExecutable pinned = PinnedExecutable.Hold(identity.Path);
        if (pinned.Sha256 != identity.Sha256 || pinned.VolumeSerial != identity.VolumeSerial
            || !string.Equals(pinned.FileIdHex, identity.FileId, StringComparison.Ordinal) || pinned.Size != identity.Size)
        {
            pinned.Dispose();
            throw new ContainmentException(ErrorCodes.ExecutableRefused, $"'{identity.Path}' is not the file that was pinned for this session.");
        }

        return pinned;
    }
}
