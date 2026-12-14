namespace Ag1.Domain.Containment;

/// <summary>
/// The limits of a Job Object exactly as the operating system reports them (design spec §7.8 step 3). The
/// launcher sets the requested value, queries it back and compares every field before the child may run.
/// </summary>
/// <param name="LimitFlags">The <c>JOB_OBJECT_LIMIT_*</c> flags of the extended limit information.</param>
/// <param name="JobMemoryBytes">The job-wide committed-memory limit.</param>
/// <param name="ActiveProcesses">The active-process limit.</param>
/// <param name="UiRestrictions">The <c>JOB_OBJECT_UILIMIT_*</c> flags.</param>
/// <param name="CpuRateFlags">The <c>JOB_OBJECT_CPU_RATE_CONTROL_*</c> flags.</param>
/// <param name="CpuRate">The CPU rate in hundredths of a percent of the machine.</param>
public sealed record JobLimits(
    uint LimitFlags,
    long JobMemoryBytes,
    int ActiveProcesses,
    uint UiRestrictions,
    uint CpuRateFlags,
    int CpuRate)
{
    /// <summary>Kill on job close, job memory, active process and die on unhandled exception.</summary>
    public const uint RequiredLimitFlags = 0x2000 | 0x0200 | 0x0008 | 0x0400;

    /// <summary>All eight user-interface restrictions.</summary>
    public const uint AllUiRestrictions = 0xFF;

    /// <summary>Rate control enabled as a hard cap.</summary>
    public const uint HardCpuCapFlags = 0x1 | 0x4;

    /// <summary>95 % of the machine, so a runaway child cannot starve the Host.</summary>
    public const int CpuRateCap = 9_500;

    /// <summary>The limits every contained job must carry for <paramref name="caps"/>.</summary>
    public static JobLimits For(ResourceCaps caps) =>
        new(RequiredLimitFlags, caps.JobMemoryBytes, caps.ActiveProcesses, AllUiRestrictions, HardCpuCapFlags, CpuRateCap);
}
