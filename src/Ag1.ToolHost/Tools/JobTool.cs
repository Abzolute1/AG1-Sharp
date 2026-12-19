using System.Collections.Concurrent;
using Ag1.Contracts.Tools;
using Ag1.Domain.Containment;
using Ag1.Domain.Errors;
using Ag1.Domain.Ids;
using Ag1.Domain.StateMachines;
using Ag1.Domain.Tools;
using Ag1.Security.Windows.Launching;
using Ag1.ToolHost.Execution;
using Ag1.Tools;
using Ag1.Tools.Arguments;
using Ag1.Tools.Data;
using Ag1.Tools.Text;

namespace Ag1.ToolHost.Tools;

/// <summary>
/// <c>job</c> (design spec P4.4 contract 15; plan revision 51, J1 to J7): a command started as <c>shell</c> starts
/// one, with the interpreter the Host pinned and the binding it approved, that outlives the call. It runs in a job
/// object of its own, so that the end-of-call sweep of other commands spares it and <c>stop</c> ends its whole tree.
/// The table is the tool host process's: one per session and tier, and only the Kernel names a job.
/// </summary>
internal sealed class JobTool : ITool
{
    /// <summary>The most jobs live at once (contract 15).</summary>
    public const int MaxLive = 20;

    private const int DefaultTailBytes = 8 * 1024;

    private static readonly ConcurrentDictionary<JobId, RunningJob> Table = new();

    public string Name => ToolNames.Job;

    public async ValueTask<ToolOutcome> RunAsync(ToolContext context, ReadOnlyMemory<byte> arguments, CancellationToken cancellationToken)
    {
        JobArguments call = ToolJson.ReadArguments<JobArguments>(arguments.Span);
        if (!JobId.TryParse(call.JobId, out JobId job))
        {
            throw new ToolException(ErrorCodes.ToolArgumentsInvalid, "A job call names its job.");
        }

        if (string.Equals(call.Action, "start", StringComparison.Ordinal))
        {
            return Start(context, call, job);
        }

        if (!Table.TryGetValue(job, out RunningJob? running))
        {
            return ToolOutcome.Read(new JobData(call.Action, call.JobId!, "lost", Pid: null, ExitCode: null, OutputBytes: 0, Tail: string.Empty));
        }

        if (string.Equals(call.Action, "stop", StringComparison.Ordinal) || running.Stopping)
        {
            // A job the owner stopped is seen once its end is (C39): a call that follows the stop reports the exit.
            await running.StopAsync().ConfigureAwait(false);
        }

        int bytes = string.Equals(call.Action, "tail", StringComparison.Ordinal) ? call.Bytes ?? DefaultTailBytes : DefaultTailBytes;
        if (running.Exited && running.OutputBytes > 0)
        {
            // The output goes with the exit, for the Kernel to keep beside job.exited (J4): whole, the first time, when it was kept whole
            // (2026-12-11); its end otherwise.
            if (!await running.SendWholeAsync(part => context.Output.WriteAsync(ToolStreams.Output, part, cancellationToken)).ConfigureAwait(false))
            {
                await context.Output.WriteAsync(ToolStreams.Output, running.Tail(RunningJob.RingBytes), cancellationToken).ConfigureAwait(false);
            }
        }

        var data = new JobData(call.Action, call.JobId!, running.Exited ? "exited" : "running", running.ProcessId, running.Exited ? running.ExitCode : null, running.OutputBytes, TextFile.DecodeUtf8ForDisplay(running.Tail(bytes)));
        EffectCertainty effect = string.Equals(call.Action, "stop", StringComparison.Ordinal) ? EffectCertainty.Committed : EffectCertainty.None;
        return new ToolOutcome(ToolStatus.Succeeded, effect, ToolJson.WriteData(data));
    }

    /// <summary>
    /// Ends <paramref name="job"/>'s process tree at once, for the owner's stop (plan revision 95, C39); a job this tool host does not
    /// run, or one that has exited, is left as it is. Its exit is reported by the next call that names it.
    /// </summary>
    public static void StopNow(JobId job)
    {
        if (Table.TryGetValue(job, out RunningJob? running) && !running.Exited)
        {
            running.StopNow();
        }
    }

    private static ToolOutcome Start(ToolContext context, JobArguments call, JobId job)
    {
        if (context.Config.Tier == ContainmentTier.ReadOnly)
        {
            throw new ToolException(ErrorCodes.ToolArgumentsInvalid, "A job runs in the write tier only.");
        }

        if (context.Config.Tier != ContainmentTier.HostControl && CommandRequirements.IsNetworkCommand(call.Command ?? string.Empty))
        {
            const string message = "A background job has no network and is never run again with the user's rights, so this command was not started. Run it with shell.";
            var data = new JobData("start", call.JobId!, "blocked", Pid: null, ExitCode: null, OutputBytes: 0, Tail: message);
            return ToolOutcome.Failed(new ToolFailure(ErrorCodes.ToolHostFailed.Value, ErrorCodes.ToolHostFailed.Class, message), data: ToolJson.WriteData(data));
        }

        if (context.Config.Tier != ContainmentTier.HostControl && CommandRequirements.IsDotnetBuildThatNeedsHostControl(call.Command ?? string.Empty))
        {
            const string message = "The sandbox cannot start parallel MSBuild workers. Add -m:1 to the build command and start the job again.";
            var data = new JobData("start", call.JobId!, "blocked", Pid: null, ExitCode: null, OutputBytes: 0, Tail: message);
            return ToolOutcome.Failed(new ToolFailure(ErrorCodes.ToolHostFailed.Value, ErrorCodes.ToolHostFailed.Class, message), data: ToolJson.WriteData(data));
        }

        if (ProcessControlPolicy.IsRefused(call.Command ?? string.Empty))
        {
            const string message = "AG1 does not start a background shell job that stops or kills operating-system processes; nothing was started. Use job action stop with the jobId of the AG1 background command that needs to end.";
            var data = new JobData("start", call.JobId!, "blocked", Pid: null, ExitCode: null, OutputBytes: 0, Tail: message);
            return ToolOutcome.Failed(new ToolFailure(ErrorCodes.ProcessControlRefused.Value, ErrorCodes.ProcessControlRefused.Class, message), data: ToolJson.WriteData(data));
        }

        if (context.Config.Tier == ContainmentTier.HostControl && HostControlShellPolicy.Refusal(call.Command ?? string.Empty) is { } safety)
        {
            var data = new JobData("start", call.JobId!, "blocked", Pid: null, ExitCode: null, OutputBytes: 0, Tail: safety);
            return ToolOutcome.Failed(new ToolFailure(ErrorCodes.HostControlSafetyRefused.Value, ErrorCodes.HostControlSafetyRefused.Class, safety), data: ToolJson.WriteData(data));
        }

        string shell = call.Shell ?? ShellInvocation.PowerShell;
        InterpreterIdentity interpreter = context.Config.Interpreters.FirstOrDefault(candidate => string.Equals(candidate.Shell, shell, StringComparison.Ordinal))
            ?? throw new ToolException(ErrorCodes.ToolArgumentsInvalid, ShellInvocation.Unavailable(shell));
        CommandBinding binding = ShellInvocation.Binding(interpreter, call.Command ?? string.Empty, call.Cwd, ToolLimits.JobLifetimeMs);
        if (context.CommandDigest is not { } bound || bound != binding.Digest)
        {
            throw new ToolException(ErrorCodes.TicketDigestMismatch, "The command to start is not the command that was approved; nothing was started.");
        }

        if (Table.ContainsKey(job) || Table.Values.Count(static live => !live.Exited) >= MaxLive)
        {
            throw new ToolException(ErrorCodes.JobLimitReached, $"This session runs {MaxLive} jobs already, or the job exists; nothing was started.");
        }

        string working = context.Workspace.DirectoryPath(call.Cwd);
        string directory = ShellInvocation.StartsInWorkspaceRoot(shell) ? context.Workspace.DirectoryPath(null) : working;
        ChildCommand command;
        using (PinnedExecutable pinned = ShellTool.Pin(interpreter))
        {
            command = ChildCommand.StartInOwnJob(pinned.Path, binding.CommandLine, directory);
        }

        var running = new RunningJob(command, context.Time, TimeSpan.FromMilliseconds(ToolLimits.JobLifetimeMs));
        Table[job] = running;
        return new ToolOutcome(ToolStatus.Succeeded, EffectCertainty.Committed, ToolJson.WriteData(new JobData("start", call.JobId!, "running", running.ProcessId, ExitCode: null, OutputBytes: 0, Tail: string.Empty)));
    }
}
