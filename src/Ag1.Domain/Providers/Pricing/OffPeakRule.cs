namespace Ag1.Domain.Providers.Pricing;

/// <summary>
/// Lower rates outside a provider's peak hours (DeepSeek's, as read on 2026-12-03). A request that began and ended outside them is
/// priced at <paramref name="Rates"/>, exactly. A request that touched them is priced at the period's own rates as at most what it
/// cost: the provider also bills some days off peak that this rule cannot name (public holidays), and does not say whether the start
/// or the end of a request decides.
/// </summary>
/// <param name="Rates">The off-peak rates.</param>
/// <param name="Peak">The peak hours, in UTC.</param>
/// <param name="WeekdaysOnly">Whether only Monday to Friday has peak hours.</param>
public sealed record OffPeakRule(TokenRates Rates, IReadOnlyList<PeakHours> Peak, bool WeekdaysOnly)
{
    /// <summary>Whether <paramref name="at"/> is in a peak hour.</summary>
    public bool IsPeak(DateTimeOffset at) =>
        !(WeekdaysOnly && at.UtcDateTime.DayOfWeek is DayOfWeek.Saturday or DayOfWeek.Sunday) && Peak.Any(hours => hours.Holds(at));
}
