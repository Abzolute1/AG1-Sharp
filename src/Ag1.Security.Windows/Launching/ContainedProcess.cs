using Ag1.Domain.Containment;
using Ag1.Domain.Errors;
using Ag1.Domain.Ids;
using Ag1.Domain.Ports;
using Microsoft.Win32.SafeHandles;

namespace Ag1.Security.Windows.Launching;

/// <summary>
/// A running contained process tree. When its root exits, its wall-clock limit passes or it is disposed, the
/// whole job is terminated, its accounting is read and journaled (design spec §7.8 step 8).
/// </summary>
internal sealed class ContainedProcess : IContainedProcess
{
    private const int GraceMilliseconds = 2_000;

    private readonly IProcessNative _native;
    private readonly IContainmentJournal _journal;
    private readonly LaunchRequest _request;
    private readonly EventId _launched;
    private readonly PreparedLaunch _launch;
    private readonly CancellationTokenSource _stop = new();
    private readonly TaskCompletionSource _exited = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private readonly ProcessWaitHandle _waitHandle;
    private readonly RegisteredWaitHandle _registration;

    /// <summary>Takes ownership of a launch whose process has just been resumed, and starts watching it.</summary>
    public ContainedProcess(
        IProcessNative native,
        IContainmentJournal journal,
        TimeProvider time,
        LaunchRequest request,
        EventId launched,
        PreparedLaunch launch)
    {
        _native = native;
        _journal = journal;
        _request = request;
        _launched = launched;
        _launch = launch;
        Receipt = launch.Receipt!;
        _waitHandle = new ProcessWaitHandle(launch.Process!.Process);
        _registration = ThreadPool.RegisterWaitForSingleObject(
            _waitHandle,
            static (state, _) => ((TaskCompletionSource)state!).TrySetResult(),
            _exited,
            Timeout.Infinite,
            executeOnlyOnce: true);
        Completion = RunAsync(time);
    }

    /// <inheritdoc />
    public LaunchReceipt Receipt { get; }

    /// <inheritdoc />
    public Stream StandardInput => _launch.Pipes.Input;

    /// <inheritdoc />
    public Stream StandardOutput => _launch.Pipes.Output;

    /// <inheritdoc />
    public Stream StandardError => _launch.Pipes.Error;

    /// <inheritdoc />
    public Task<ContainedExit> Completion { get; }

    /// <inheritdoc />
    public async ValueTask DisposeAsync()
    {
        await _stop.CancelAsync().ConfigureAwait(false);

        // How the run ended is reported by Completion; disposal only waits for the tree to be gone.
        await ((Task)Completion).ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);
        _registration.Unregister(waitObject: null);
        _waitHandle.Dispose();
        _launch.Dispose();
        _stop.Dispose();
    }

    private async Task<ContainedExit> RunAsync(TimeProvider time)
    {
        SafeFileHandle job = _launch.Job;
        SafeFileHandle process = _launch.Process!.Process;
        Task limit = Task.Delay(TimeSpan.FromMilliseconds(_request.TimeoutMs), time, _stop.Token);
        Task first = await Task.WhenAny(_exited.Task, limit).ConfigureAwait(false);

        // The root exited by itself, or the limit passed, or the owner let go. In every case the tree ends now.
        bool timedOut = first != _exited.Task;
        _native.TerminateJob(job);

        // §7.8 step 8 (revision 13, row D-P4-27): one deadline of 2 s, from the termination, for every process.
        JobAccounting accounting = default;
        bool ended = SpinWait.SpinUntil(
            () => _native.WaitForExit(process, 0) && (accounting = _native.QueryAccounting(job)).ActiveProcesses == 0,
            GraceMilliseconds);
        if (!ended)
        {
            throw new ContainmentException(
                ErrorCodes.ContainmentCleanupFailed,
                $"Process {Receipt.Pid} or one of its descendants was still alive {GraceMilliseconds} ms after its job was terminated.");
        }

        // The accounting is read, the handles are closed, and only then is the exit journaled. The pipes stay open
        // for the owner, who may still be reading what the process wrote.
        int exitCode = _native.ExitCode(process);
        _registration.Unregister(waitObject: null);
        _launch.CloseEnded();
        var exit = new ContainedExit(exitCode, timedOut, accounting.PeakJobMemoryBytes, accounting.TotalProcesses);
        await _journal.ExitedAsync(_request.WorkspaceId, _launched, Receipt.Pid, exit, CancellationToken.None).ConfigureAwait(false);
        return exit;
    }

    /// <summary>Lets the thread pool wait on the process handle, which stays owned by the launch.</summary>
    private sealed class ProcessWaitHandle : WaitHandle
    {
        public ProcessWaitHandle(SafeFileHandle process) =>
            SafeWaitHandle = new SafeWaitHandle(process.DangerousGetHandle(), ownsHandle: false);
    }
}
