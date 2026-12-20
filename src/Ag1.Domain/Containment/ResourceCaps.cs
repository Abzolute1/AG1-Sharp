using Ag1.Domain.Errors;

namespace Ag1.Domain.Containment;

/// <summary>
/// The job-wide resource limits of a contained process tree (design spec §6.3). A caller may ask for less than
/// its tier's default, never for more.
/// </summary>
/// <param name="JobMemoryBytes">The most committed memory the whole tree may hold.</param>
/// <param name="ActiveProcesses">The most processes that may be alive in the tree at once.</param>
public sealed record ResourceCaps(long JobMemoryBytes, int ActiveProcesses)
{
    private const long Gibibyte = 1L << 30;

    /// <summary>The default, and the ceiling, for <paramref name="tier"/>.</summary>
    public static ResourceCaps DefaultFor(ContainmentTier tier) => tier switch
    {
        ContainmentTier.ReadOnly => new ResourceCaps(2 * Gibibyte, 64),
        ContainmentTier.Write or ContainmentTier.WriteNet => new ResourceCaps(4 * Gibibyte, 256),
        ContainmentTier.HostControl => new ResourceCaps(8 * Gibibyte, 256),
        _ => throw new ContainmentException(ErrorCodes.LaunchRequestInvalid, "A launch must name one of the four tiers."),
    };

    /// <summary>The committed memory a tool host keeps for itself from its tier's job, at most a quarter of it (audit 2026-12-02, C6).</summary>
    public const long ToolHostReserveBytes = 512L << 20;

    /// <summary>The processes a tool host keeps for itself from its tier's job, at most a quarter of them (audit 2026-12-02, C6).</summary>
    public const int ToolHostReserveProcesses = 8;

    /// <summary>
    /// What the commands a tool host starts may hold together, inside a job of their own nested in the tool host's: these
    /// limits less the tool host's reserve, so that a command at its limit leaves the tool host what it needs to go on
    /// (audit 2026-12-02, C6).
    /// </summary>
    public static long CommandsMemoryBytes(long jobMemoryBytes) => jobMemoryBytes - Math.Min(ToolHostReserveBytes, jobMemoryBytes / 4);

    /// <inheritdoc cref="CommandsMemoryBytes"/>
    public static int CommandsProcesses(int activeProcesses) => activeProcesses - Math.Min(ToolHostReserveProcesses, activeProcesses / 4);

    /// <summary>
    /// Bound a burst of process starts and exits so that the Host can still answer and cancel work. Use 16
    /// processes per logical processor with room for 64 on smaller machines, always subject to the tier and reserve.
    /// </summary>
    public static int CommandsProcesses(int activeProcesses, int processorCount) =>
        (int)Math.Min(CommandsProcesses(activeProcesses), 16L * Math.Max(4, processorCount));

    /// <summary>Whether both limits are positive and no looser than <paramref name="ceiling"/>.</summary>
    public bool IsWithin(ResourceCaps ceiling) =>
        JobMemoryBytes > 0
        && JobMemoryBytes <= ceiling.JobMemoryBytes
        && ActiveProcesses > 0
        && ActiveProcesses <= ceiling.ActiveProcesses;
}
