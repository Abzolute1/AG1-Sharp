using Ag1.Domain.Containment;
using Ag1.Security.Windows.Launching;
using Microsoft.Win32.SafeHandles;

namespace Ag1.Probe.Tests.Support;

/// <summary>
/// The real operating-system layer, which on request stops terminating jobs. A Host that dies cannot terminate
/// anything: all that happens is that its handles close. With <see cref="OnlyCloseHandles"/> set, the launcher's
/// requests to terminate a job are withheld, so the one thing that can still end the process tree is the closing
/// of the job handle (probe P8, design spec P2.4 contract 9).
/// </summary>
internal sealed class HandleClosingNative : IProcessNative
{
    private readonly Win32ProcessNative _real = new();

    /// <summary>While true, no job is terminated; its handle is merely closed when the launch is disposed.</summary>
    public bool OnlyCloseHandles { get; set; }

    /// <summary>Runs each time a termination is withheld. The last time is just before the handles close.</summary>
    public Action? TerminationWithheld { get; set; }

    public SafeFileHandle CreateJob() => _real.CreateJob();

    public void SetJobLimits(SafeFileHandle job, JobLimits limits) => _real.SetJobLimits(job, limits);

    public JobLimits QueryJobLimits(SafeFileHandle job) => _real.QueryJobLimits(job);

    public SuspendedProcess CreateSuspended(ProcessStart start) => _real.CreateSuspended(start);

    public TokenFacts QueryTokenFacts(SuspendedProcess process, SafeFileHandle job) => _real.QueryTokenFacts(process, job);

    public void Resume(SuspendedProcess process) => _real.Resume(process);

    public void TerminateJob(SafeFileHandle job)
    {
        if (OnlyCloseHandles)
        {
            TerminationWithheld?.Invoke();
            return;
        }

        _real.TerminateJob(job);
    }

    public bool WaitForExit(SafeFileHandle process, int milliseconds) => _real.WaitForExit(process, milliseconds);

    public int ExitCode(SafeFileHandle process) => _real.ExitCode(process);

    public JobAccounting QueryAccounting(SafeFileHandle job) => _real.QueryAccounting(job);
}
