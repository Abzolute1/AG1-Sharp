namespace Ag1.Domain.Providers.Pricing;

/// <summary>The tokens of one model request, each counted once (cost meter of 2026-12-03).</summary>
/// <param name="FreshInput">Input tokens neither read from nor written to the provider's cache.</param>
/// <param name="CacheRead">Input tokens read from the cache.</param>
/// <param name="CacheWrite">Input tokens written to the cache, for either lifetime.</param>
/// <param name="CacheWriteLong">The part of <paramref name="CacheWrite"/> written for the longer lifetime.</param>
/// <param name="Output">Output tokens, reasoning included.</param>
/// <param name="Reasoning">The part of <paramref name="Output"/> that was reasoning.</param>
public sealed record UsageTokens(long FreshInput, long CacheRead, long CacheWrite, long CacheWriteLong, long Output, long Reasoning)
{
    /// <summary>Every input token of the request: what a long-prompt price is judged by.</summary>
    public long Prompt => FreshInput + CacheRead + CacheWrite;

    /// <summary>
    /// The tokens of a response as its provider counted them: <paramref name="input"/> every input token, of which
    /// <paramref name="cached"/> were read from the cache and <paramref name="written"/> written to it, <paramref name="writtenLong"/>
    /// of those for the longer lifetime; <paramref name="output"/> every output token, of which <paramref name="reasoning"/> reasoning.
    /// A part reported larger than its whole is cut to it, so that no count is negative.
    /// </summary>
    public static UsageTokens Of(long input, long cached, long written, long writtenLong, long output, long reasoning)
    {
        input = Math.Max(0, input);
        cached = Math.Clamp(cached, 0, input);
        written = Math.Clamp(written, 0, input - cached);
        output = Math.Max(0, output);
        return new UsageTokens(input - cached - written, cached, written, Math.Clamp(writtenLong, 0, written), output, Math.Clamp(reasoning, 0, output));
    }
}
