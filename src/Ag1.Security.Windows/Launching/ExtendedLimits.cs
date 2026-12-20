namespace Ag1.Security.Windows.Launching;

/// <summary>The limit flags, the job-wide memory limit and the active-process limit of a job, as the operating system reports them.</summary>
/// <param name="Flags">The <c>JOB_OBJECT_LIMIT_*</c> flags.</param>
/// <param name="JobMemoryBytes">The job-wide committed-memory limit; 0 when <see cref="JobMemory"/> is not set.</param>
/// <param name="ActiveProcesses">The active-process limit; 0 when <see cref="ActiveProcess"/> is not set.</param>
internal sealed record ExtendedLimits(uint Flags, long JobMemoryBytes, int ActiveProcesses)
{
    /// <summary><c>JOB_OBJECT_LIMIT_ACTIVE_PROCESS</c>.</summary>
    public const uint ActiveProcess = 0x0008;

    /// <summary><c>JOB_OBJECT_LIMIT_JOB_MEMORY</c>.</summary>
    public const uint JobMemory = 0x0200;

    /// <summary><c>JOB_OBJECT_LIMIT_DIE_ON_UNHANDLED_EXCEPTION</c>.</summary>
    public const uint DieOnUnhandledException = 0x0400;

    /// <summary><c>JOB_OBJECT_LIMIT_KILL_ON_JOB_CLOSE</c>.</summary>
    public const uint KillOnJobClose = 0x2000;

    /// <summary>
    /// The limits of the job the commands of a process in a job with <paramref name="outer"/> are started in: kill on
    /// close and die on an unhandled exception, and each limit the outer job has, less the tool host's reserve
    /// (audit 2026-12-02, C6). A limit the outer job does not have, the commands' job does not have either.
    /// </summary>
    public static ExtendedLimits ForCommands(ExtendedLimits outer) => ForCommands(outer, Environment.ProcessorCount);

    /// <inheritdoc cref="ForCommands(ExtendedLimits)"/>
    internal static ExtendedLimits ForCommands(ExtendedLimits outer, int processorCount)
    {
        ArgumentNullException.ThrowIfNull(outer);
        bool memory = (outer.Flags & JobMemory) != 0 && outer.JobMemoryBytes > 0;
        bool processes = (outer.Flags & ActiveProcess) != 0 && outer.ActiveProcesses > 0;
        return new ExtendedLimits(
            KillOnJobClose | DieOnUnhandledException | (memory ? JobMemory : 0) | (processes ? ActiveProcess : 0),
            memory ? Domain.Containment.ResourceCaps.CommandsMemoryBytes(outer.JobMemoryBytes) : 0,
            processes ? Domain.Containment.ResourceCaps.CommandsProcesses(outer.ActiveProcesses, processorCount) : 0);
    }
}
