namespace Ag1.Domain.Providers.Pricing;

/// <summary>
/// What tokens of each kind cost (cost meter of 2026-12-03), each in millionths of the currency per million tokens, which is also
/// millionths of a millionth of the currency per token: a whole number for every price a provider states to six decimals, so that a
/// cost is exact and is summed without rounding. Null is unknown, never free.
/// </summary>
/// <param name="Input">An input token neither read from nor written to the provider's cache.</param>
/// <param name="Output">An output token, reasoning included.</param>
/// <param name="CacheRead">An input token read from the cache.</param>
/// <param name="CacheWrite">An input token written to the cache for the provider's default, shorter lifetime.</param>
/// <param name="CacheWriteLong">An input token written to the cache for its longer lifetime.</param>
public sealed record TokenRates(long? Input = null, long? Output = null, long? CacheRead = null, long? CacheWrite = null, long? CacheWriteLong = null)
{
    /// <summary>The largest price per million tokens a rate holds.</summary>
    public const decimal MaxPerMillion = 1_000_000m;

    /// <summary>The rate of a price per million tokens, such as 2.50, in the unit here; null for null.</summary>
    /// <exception cref="ArgumentOutOfRangeException">The price is negative, above <see cref="MaxPerMillion"/>, or has more than six decimals.</exception>
    public static long? Of(decimal? perMillion)
    {
        if (perMillion is not { } price)
        {
            return null;
        }

        decimal scaled = price * 1_000_000m;
        return price < 0 || price > MaxPerMillion || scaled != decimal.Truncate(scaled)
            ? throw new ArgumentOutOfRangeException(nameof(perMillion), "A price per million tokens is 0 to a million, with at most six decimals.")
            : (long)scaled;
    }

    /// <summary>The first thing wrong with the rates, or null.</summary>
    public string? Check() => new[] { Input, Output, CacheRead, CacheWrite, CacheWriteLong }.Any(static rate => rate is < 0) ? "a rate is negative" : null;
}
