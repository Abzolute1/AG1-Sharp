using Ag1.Domain.Containment;
using Microsoft.Win32.SafeHandles;

namespace Ag1.Security.Windows.Launching;

/// <summary>
/// The operating-system calls of a contained launch, one method per step of design spec §7.8. The launcher
/// talks to the system only through this, so a test can stand in the middle and return altered readback values
/// to prove that the launcher fails closed (AC-2.03).
/// </summary>
internal interface IProcessNative
{
    /// <summary>Creates an unnamed Job Object.</summary>
    SafeFileHandle CreateJob();

    /// <summary>Sets the extended limits, the user-interface restrictions and the CPU rate cap.</summary>
    void SetJobLimits(SafeFileHandle job, JobLimits limits);

    /// <summary>Queries the same three back from the operating system.</summary>
    JobLimits QueryJobLimits(SafeFileHandle job);

    /// <summary>Creates the process suspended, already inside the job, with only its three pipes inherited.</summary>
    SuspendedProcess CreateSuspended(ProcessStart start);

    /// <summary>Reads the token of the suspended process and whether it is in the job.</summary>
    TokenFacts QueryTokenFacts(SuspendedProcess process, SafeFileHandle job);

    /// <summary>Lets the process run. Called exactly once, after every check has passed and the launch is journaled.</summary>
    void Resume(SuspendedProcess process);

    /// <summary>Terminates every process in the job.</summary>
    void TerminateJob(SafeFileHandle job);

    /// <summary>Waits for the process to end; false when it has not ended in time.</summary>
    bool WaitForExit(SafeFileHandle process, int milliseconds);

    /// <summary>The exit code of an ended process.</summary>
    int ExitCode(SafeFileHandle process);

    /// <summary>The job's accounting: peak memory, processes ever created, processes still alive.</summary>
    JobAccounting QueryAccounting(SafeFileHandle job);
}
