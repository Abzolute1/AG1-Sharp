namespace Ag1.Domain.Providers.Pricing;

/// <summary>A model's prices over a span of days, as its provider states them.</summary>
/// <param name="From">The first day, in UTC, these prices hold; null for always before <paramref name="Until"/>.</param>
/// <param name="Until">The last day, in UTC, they hold; null for from <paramref name="From"/> on.</param>
/// <param name="Rates">The rates.</param>
/// <param name="LongContext">The rates of a long prompt, when the provider prices one apart.</param>
/// <param name="OffPeak">The rates outside peak hours, when the provider has them.</param>
public sealed record PricePeriod(DateOnly? From, DateOnly? Until, TokenRates Rates, PriceTier? LongContext = null, OffPeakRule? OffPeak = null)
{
    /// <summary>Whether the period holds on <paramref name="day"/>.</summary>
    public bool Holds(DateOnly day) => (From is null || day >= From) && (Until is null || day <= Until);
}
