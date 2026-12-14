using System.Text;
using Ag1.Domain.Errors;
using Ag1.Domain.Tools;
using Ag1.Security.Windows.Launching;
using Ag1.ToolHost.Execution;
using Ag1.Tools;
using Ag1.Tools.Arguments;
using Ag1.Tools.Data;
using Ag1.Tools.Git;

namespace Ag1.ToolHost.Tools;

/// <summary>
/// <c>repo</c> (P4.4 contract 17; plan revision 49, design notes E1 to E3): the pinned
/// <c>git.exe</c>, held and compared with its identity as <c>check</c> holds its program, run at the workspace root in
/// the call's tier with git's fixed options and variables. Its output stops at 8 MiB; the result shows its start.
/// </summary>
internal sealed class RepoTool : ITool
{
    public string Name => ToolNames.Repo;

    public async ValueTask<ToolOutcome> RunAsync(ToolContext context, ReadOnlyMemory<byte> arguments, CancellationToken cancellationToken)
    {
        RepoArguments call = ToolJson.ReadArguments<RepoArguments>(arguments.Span);
        IReadOnlyList<string> argv = GitCommand.Arguments(call);
        InterpreterIdentity git = context.Config.Interpreters.FirstOrDefault(static candidate => string.Equals(candidate.Shell, GitCommand.PinnedName, StringComparison.Ordinal))
            ?? throw new ToolException(ErrorCodes.VerifierUnavailable, "git.exe is not pinned for this session; it is in no granted toolchain.");

        ChildCommand command;
        using (PinnedExecutable started = Hold(git))
        {
            command = ChildCommand.Start(started.Path, GitCommand.CommandLine(started.Path, argv), context.Workspace.DirectoryPath(null), GitCommand.Variables);
        }

        using (command)
        using (var run = new ShellRun(command, context, "git", GitCommand.OutputLimitBytes, ToolLimits.LargeResultBytes))
        {
            ToolOutcome outcome = await run.CompleteAsync(cancellationToken).ConfigureAwait(false);
            ShellData shell = ToolJson.ReadData<ShellData>(outcome.Data)!;
            var data = new RepoData(call.Action, shell.ExitCode, Encoding.UTF8.GetString(run.Head), shell.OutputBytes, shell.OutputSha256, shell.TimedOut, shell.OutputLimit);

            // git reads and writes nothing in T1 but its own output: no effect on the workspace is claimed.
            return outcome with { Effect = Domain.StateMachines.EffectCertainty.None, Data = ToolJson.WriteData(data) };
        }
    }

    /// <summary>Holds the pinned file and requires the digest, volume serial, file id and size it was pinned with.</summary>
    internal static PinnedExecutable Hold(InterpreterIdentity identity)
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
