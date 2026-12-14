namespace Ag1.Domain.Policy;

/// <summary>
/// The fixed numbers of a goal's budget ledger (design spec P4.4 contract 11, fixed rule F-6), shared by the
/// journal that enforces them and the Kernel that plans within them, so the two can never disagree.
/// </summary>
public static class BudgetArithmetic
{
    /// <summary>The share of each limit kept for verification-class work, in percent.</summary>
    public const int ReservePercent = 15;

    /// <summary>The uncertainty margin a model request reserves on top of its estimated input and maximum output.</summary>
    public const long Margin = 2_048;

    /// <summary>The most unresolved reservations a goal carries before it stalls: one more stalls it.</summary>
    public const int MaxUnresolved = 3;

    /// <summary>How many tokens read from the provider's cache cost as much as one token that is not (audit of 2026-12-02, G4).</summary>
    public const int CacheReadsPerToken = 10;

    /// <summary>
    /// The tokens a model request that was answered is charged (audit of 2026-12-02, G4), the one rule for it: the input
    /// the provider did not read from its cache, cache creation included, and the output, in full; the input it read
    /// from its cache at a tenth, rounded up, which is what such a read costs. <paramref name="input"/> is every input
    /// token the provider counted and <paramref name="cachedInput"/> the part of it read from the cache. A request is
    /// reserved before it is sent at its estimated input, its maximum output and the margin, all in full: no answered
    /// request can be charged more than that, so a reservation always covers its charge.
    /// </summary>
    public static long Charge(long input, long output, long cachedInput)
    {
        long cached = Math.Clamp(cachedInput, 0, Math.Max(input, 0));
        return (input - cached) + output + ((cached + CacheReadsPerToken - 1) / CacheReadsPerToken);
    }

    /// <summary>
    /// The verification reserve of <paramref name="limit"/>: 15 % of it, rounded up, so ordinary work never eats into it. Counted by the
    /// hundred so that no limit overflows, a dimension without a limit (its type's largest value) included (row D-P8-115).
    /// </summary>
    public static long ReserveOf(long limit) => ((limit / 100) * ReservePercent) + ((((limit % 100) * ReservePercent) + 99) / 100);

    /// <summary>The most that ordinary (non-verification) work may spend of <paramref name="limit"/>.</summary>
    public static long NormalCeiling(long limit) => limit - ReserveOf(limit);
}
