namespace Ag1.Domain.Providers.Pricing;

/// <summary>
/// A model's prices, as the shipped catalog states them (cost meter of 2026-12-03): one currency, and the rates of each span of days.
/// A free model (one on the owner's own server) costs nothing, exactly.
/// </summary>
/// <param name="Currency">An ISO 4217 code; empty for a free model.</param>
/// <param name="Periods">The rates of each span of days, which do not overlap.</param>
/// <param name="Free">Whether the model costs nothing.</param>
public sealed record ModelPrice(string Currency, IReadOnlyList<PricePeriod> Periods, bool Free = false)
{
    /// <summary>The price of a model that costs nothing.</summary>
    public static ModelPrice Nothing { get; } = new(string.Empty, [], Free: true);

    /// <summary>
    /// What <paramref name="tokens"/> cost for a request that began at <paramref name="started"/> and ended at <paramref name="ended"/>;
    /// null when a rate the request needs is unknown, or no period holds then: a price that is not known is never guessed.
    /// </summary>
    public PriceQuote? Quote(UsageTokens tokens, DateTimeOffset started, DateTimeOffset ended)
    {
        ArgumentNullException.ThrowIfNull(tokens);
        if (Free)
        {
            return new PriceQuote(new TokenRates(0, 0, 0, 0, 0), 0, AtMost: false);
        }

        PricePeriod? first = PeriodAt(started);
        PricePeriod? last = PeriodAt(ended);
        if (first is null || last is null)
        {
            return null;
        }

        PriceQuote? quote = Quote(first, tokens, started, ended);
        if (ReferenceEquals(first, last) || quote is null)
        {
            return quote;
        }

        // A request across a change of price: the dearer of the two, as at most what it cost.
        PriceQuote? other = Quote(last, tokens, started, ended);
        return other is null ? null : (other.CostPicos > quote.CostPicos ? other : quote) with { AtMost = true };
    }

    /// <summary>The first thing wrong with the price, or null.</summary>
    public string? Check()
    {
        if (Free)
        {
            return Periods.Count == 0 ? null : "a free model has no rates";
        }

        if (Currency.Length != 3 || !Currency.All(char.IsAsciiLetterUpper))
        {
            return "its currency is three capital letters";
        }

        foreach (PricePeriod period in Periods)
        {
            if (period.From > period.Until)
            {
                return "a period ends before it starts";
            }

            if ((period.Rates.Check() ?? period.LongContext?.Rates.Check() ?? period.OffPeak?.Rates.Check()) is { } problem)
            {
                return problem;
            }

            if (period.OffPeak is { } offPeak && offPeak.Peak.Any(static hours => hours.StartHour is < 0 or > 23 || hours.EndHour <= hours.StartHour || hours.EndHour > 24))
            {
                return "peak hours run within a day";
            }
        }

        return Periods.Any(period => Periods.Any(other => !ReferenceEquals(other, period) && Overlap(period, other))) ? "two periods overlap" : null;
    }

    private static bool Overlap(PricePeriod one, PricePeriod other) =>
        (one.From is null || other.Until is null || one.From <= other.Until) && (other.From is null || one.Until is null || other.From <= one.Until);

    private PricePeriod? PeriodAt(DateTimeOffset at)
    {
        var day = DateOnly.FromDateTime(at.UtcDateTime);
        return Periods.FirstOrDefault(period => period.Holds(day));
    }

    private static PriceQuote? Quote(PricePeriod period, UsageTokens tokens, DateTimeOffset started, DateTimeOffset ended)
    {
        TokenRates rates = period.Rates;
        bool atMost = false;
        if (period.LongContext is { } tier && tokens.Prompt > tier.PromptAbove)
        {
            rates = tier.Rates;
        }
        else if (period.OffPeak is { } offPeak)
        {
            if (offPeak.IsPeak(started) || offPeak.IsPeak(ended))
            {
                atMost = true;
            }
            else
            {
                rates = offPeak.Rates;
            }
        }

        long? cost = Sum(
            (tokens.FreshInput, rates.Input),
            (tokens.CacheRead, rates.CacheRead),
            (tokens.CacheWrite - tokens.CacheWriteLong, rates.CacheWrite),
            (tokens.CacheWriteLong, rates.CacheWriteLong),
            (tokens.Output, rates.Output));
        return cost is { } known ? new PriceQuote(rates, known, atMost) : null;
    }

    /// <summary>The sum of each count times its rate; null when a count above 0 has no known rate.</summary>
    private static long? Sum(params ReadOnlySpan<(long Count, long? Rate)> parts)
    {
        long total = 0;
        foreach ((long count, long? rate) in parts)
        {
            if (count == 0)
            {
                continue;
            }

            if (rate is not { } known)
            {
                return null;
            }

            total = checked(total + checked(count * known));
        }

        return total;
    }
}
