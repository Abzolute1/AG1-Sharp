namespace Ag1.Host.Providers.Catalog;

/// <summary>
/// The prices per million tokens of a request whose prompt (every input token, cached or not) is above <paramref name="PromptAbove"/>:
/// every token of such a request is priced so. Every null is unknown, never the same as below the threshold.
/// </summary>
/// <param name="PromptAbove">The threshold in tokens.</param>
/// <param name="Input">Input tokens.</param>
/// <param name="Output">Output tokens.</param>
/// <param name="CacheRead">Cached input tokens read.</param>
/// <param name="CacheWrite5m">Input tokens written for the shorter lifetime.</param>
/// <param name="CacheWrite1h">Input tokens written for the longer lifetime.</param>
internal sealed record CatalogPriceTier(
    long PromptAbove,
    decimal? Input = null,
    decimal? Output = null,
    decimal? CacheRead = null,
    decimal? CacheWrite5m = null,
    decimal? CacheWrite1h = null);
