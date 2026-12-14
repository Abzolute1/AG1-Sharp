using System.Globalization;
using Ag1.Domain.Providers.Pricing;

namespace Ag1.Host.Providers.Catalog;

/// <summary>
/// The cost meter's price of a model (2026-12-03), from what the catalog and the provider's list state: one period per stated price,
/// the long-prompt and off-peak rates with it. A price that cannot be read whole (no currency, a malformed day, a rate with more than six
/// decimals) is no price: the meter then counts tokens only, never a cost it does not know.
/// </summary>
internal static class CatalogPrices
{
    /// <summary>The price of <paramref name="pricing"/>, followed by <paramref name="later"/>; null when it is not known.</summary>
    public static ModelPrice? Of(CatalogPricing? pricing, IReadOnlyList<CatalogPricing>? later = null)
    {
        if (pricing is null)
        {
            return null;
        }

        if (pricing.Free == true)
        {
            return ModelPrice.Nothing;
        }

        try
        {
            CatalogPricing[] all = [pricing, .. later ?? []];
            string? currency = pricing.Currency;
            if (currency is null || all.Any(one => !string.Equals(one.Currency, currency, StringComparison.Ordinal) || one.Free == true))
            {
                return null;
            }

            var price = new ModelPrice(currency, [.. all.Select(Period)]);
            return price.Check() is null && price.Periods.Any(static period => HasRate(period.Rates)) ? price : null;
        }
        catch (Exception unreadable) when (unreadable is ArgumentOutOfRangeException or FormatException)
        {
            return null;
        }
    }

    /// <summary>The first thing wrong with a model's prices for the catalog's check, or null.</summary>
    public static string? Problem(CatalogPricing pricing, IReadOnlyList<CatalogPricing>? later)
    {
        ArgumentNullException.ThrowIfNull(pricing);
        if (pricing.Free == true)
        {
            return later is { Count: > 0 } ? "a free model has no later prices" : null;
        }

        try
        {
            CatalogPricing[] all = [pricing, .. later ?? []];
            if (all.Any(static one => one.Currency is not { Length: 3 } || one.AsOf is null || one.Source is null))
            {
                return "a price states its currency, the date it was read and its source";
            }

            var price = new ModelPrice(pricing.Currency!, [.. all.Select(Period)]);
            return price.Check();
        }
        catch (Exception unreadable) when (unreadable is ArgumentOutOfRangeException or FormatException)
        {
            return unreadable.Message;
        }
    }

    private static PricePeriod Period(CatalogPricing one) => new(
        Day(one.From),
        Day(one.Until),
        new TokenRates(TokenRates.Of(one.Input), TokenRates.Of(one.Output), TokenRates.Of(one.CacheRead), TokenRates.Of(one.CacheWrite5m), TokenRates.Of(one.CacheWrite1h)),
        one.LongContext is { } tier
            ? new PriceTier(tier.PromptAbove, new TokenRates(TokenRates.Of(tier.Input), TokenRates.Of(tier.Output), TokenRates.Of(tier.CacheRead), TokenRates.Of(tier.CacheWrite5m), TokenRates.Of(tier.CacheWrite1h)))
            : null,
        one.OffPeak is { } offPeak
            ? new OffPeakRule(
                new TokenRates(TokenRates.Of(offPeak.Input), TokenRates.Of(offPeak.Output), TokenRates.Of(offPeak.CacheRead), TokenRates.Of(offPeak.CacheWrite5m)),
                [.. offPeak.PeakHoursUtc.Select(static hours => hours.Count == 2 ? new PeakHours(hours[0], hours[1]) : throw new FormatException("Peak hours are pairs of hours."))],
                offPeak.WeekdaysOnly)
            : null);

    private static DateOnly? Day(string? text) =>
        text is null ? null : DateOnly.ParseExact(text, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None);

    private static bool HasRate(TokenRates rates) => rates.Input is not null || rates.Output is not null;
}
