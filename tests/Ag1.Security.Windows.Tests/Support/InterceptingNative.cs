using Ag1.Domain.Containment;
using Ag1.Domain.Errors;
using Ag1.Security.Windows.Launching;
using Microsoft.Win32.SafeHandles;

namespace Ag1.Security.Windows.Tests.Support;

/// <summary>
/// The real operating-system layer with a test standing in the middle: it can alter what a readback returns, run
/// code at the moment the process is about to be created, and it counts what the launcher did. Everything that
/// actually happens is real; only the answers the launcher sees can be changed.
/// </summary>
internal sealed class InterceptingNative : IProcessNative
{
    private readonly Win32ProcessNative _real = new();
    private int _limitQueries;

    /// <summary>Changes the limits returned by the readback numbered <see cref="AlterLimitsAtQuery"/>.</summary>
    public Func<JobLimits, JobLimits>? AlterLimits { get; set; }

    /// <summary>1 for the readback before the process exists, 2 for the one made on the suspended process.</summary>
    public int AlterLimitsAtQuery { get; set; } = 1;

    /// <summary>Changes the token facts returned for the suspended process.</summary>
    public Func<TokenFacts, TokenFacts>? AlterToken { get; set; }

    /// <summary>Runs just before the process is created, while the executable is pinned.</summary>
    public Action<ProcessStart>? BeforeCreate { get; set; }

    /// <summary>Makes creating the job fail, the way it fails when the system refuses.</summary>
    public bool FailCreateJob { get; set; }

    /// <summary>Makes every request to terminate a job fail.</summary>
    public bool FailTerminate { get; set; }

    public int Created { get; private set; }

    public int Resumed { get; private set; }

    public int JobsTerminated { get; private set; }

    /// <summary>The id of the last process created.</summary>
    public int? Pid { get; private set; }

    /// <summary>The handle of the last job created, as the launcher holds it.</summary>
    public SafeFileHandle? LastJob { get; private set; }

    /// <summary>The handles of the last process created, as the launcher holds them.</summary>
    public SuspendedProcess? LastProcess { get; private set; }

    public SafeFileHandle CreateJob() =>
        FailCreateJob
            ? throw new ContainmentException(ErrorCodes.ContainmentSetupFailed, "CreateJobObject failed (made to fail by the test).")
            : LastJob = _real.CreateJob();

    public void SetJobLimits(SafeFileHandle job, JobLimits limits) => _real.SetJobLimits(job, limits);

    public JobLimits QueryJobLimits(SafeFileHandle job)
    {
        JobLimits actual = _real.QueryJobLimits(job);
        return ++_limitQueries == AlterLimitsAtQuery && AlterLimits is { } alter ? alter(actual) : actual;
    }

    /// <summary>How many of the next process creations fail the way Windows fails them when it is out of resources (error 1450).</summary>
    public int RefuseForResources { get; set; }

    /// <summary>How many process creations were refused that way.</summary>
    public int RefusedForResources { get; private set; }

    public SuspendedProcess CreateSuspended(ProcessStart start)
    {
        if (RefuseForResources > 0)
        {
            RefuseForResources--;
            RefusedForResources++;
            throw SystemResources.Failure(ErrorCodes.ContainmentSetupFailed, "CreateProcessW", SystemResources.NoSystemResources);
        }

        BeforeCreate?.Invoke(start);
        SuspendedProcess process = _real.CreateSuspended(start);
        Created++;
        Pid = process.Pid;
        LastProcess = process;
        return process;
    }

    public TokenFacts QueryTokenFacts(SuspendedProcess process, SafeFileHandle job)
    {
        TokenFacts actual = _real.QueryTokenFacts(process, job);
        return AlterToken is { } alter ? alter(actual) : actual;
    }

    public void Resume(SuspendedProcess process)
    {
        Resumed++;
        _real.Resume(process);
    }

    public void TerminateJob(SafeFileHandle job)
    {
        JobsTerminated++;
        if (FailTerminate)
        {
            throw new ContainmentException(ErrorCodes.ContainmentCleanupFailed, "TerminateJobObject failed (made to fail by the test).");
        }

        _real.TerminateJob(job);
    }

    public bool WaitForExit(SafeFileHandle process, int milliseconds) => _real.WaitForExit(process, milliseconds);

    public int ExitCode(SafeFileHandle process) => _real.ExitCode(process);

    public JobAccounting QueryAccounting(SafeFileHandle job) => _real.QueryAccounting(job);
}
