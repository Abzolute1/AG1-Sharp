namespace Ag1.CrashWriter;

/// <summary>
/// The deterministic plan the crash writer follows, shared with the tests that kill it: how many events batch
/// <c>iteration</c> carries for a given seed. Knowing every batch size lets a test prove that the journal's head
/// after a kill lies exactly on a batch boundary.
/// </summary>
public static class CrashPlan
{
    /// <summary>The largest batch the writer appends.</summary>
    public const int MaxBatchSize = 8;

    /// <summary>The number of events in batch <paramref name="iteration"/> (1-based) for <paramref name="seed"/>: 1 to 8.</summary>
    public static int BatchSize(int seed, int iteration)
    {
        ulong mixed = ((ulong)(uint)seed << 32) | (uint)iteration;
        mixed += 0x9E3779B97F4A7C15UL;
        mixed = (mixed ^ (mixed >> 30)) * 0xBF58476D1CE4E5B9UL;
        mixed = (mixed ^ (mixed >> 27)) * 0x94D049BB133111EBUL;
        mixed ^= mixed >> 31;
        return 1 + (int)(mixed % MaxBatchSize);
    }
}
