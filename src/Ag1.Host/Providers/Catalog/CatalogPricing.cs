namespace Ag1.Host.Providers.Catalog;

/// <summary>
/// A model's prices per million tokens, as the provider's own page stated them on <see cref="AsOf"/>; every null is unknown, never free
/// (cost meter of 2026-12-03).
/// </summary>
/// <param name="Input">Input tokens neither read from nor written to the cache.</param>
/// <param name="Output">Output tokens, reasoning included.</param>
/// <param name="CacheRead">Cached input tokens read.</param>
/// <param name="CacheWrite5m">
/// Input tokens written to the cache for the provider's default, shorter lifetime: five minutes at Anthropic, thirty at OpenAI.
/// </param>
/// <param name="CacheWrite1h">Input tokens written for the longer lifetime: an hour at Anthropic, twelve at OpenAI.</param>
/// <param name="Currency">An ISO 4217 code.</param>
/// <param name="AsOf">The date the prices were read, <c>yyyy-MM-dd</c>.</param>
/// <param name="Source">Where: the provider's page.</param>
/// <param name="Free">True for a model that costs nothing.</param>
/// <param name="LongContext">The prices of a request whose prompt is longer than the provider's threshold, when it prices one apart.</param>
/// <param name="OffPeak">The prices outside the provider's peak hours, when it has them.</param>
/// <param name="From">The first day (UTC, <c>yyyy-MM-dd</c>) these prices hold; null for any day before <paramref name="Until"/>.</param>
/// <param name="Until">The last day (UTC) they hold; null for every day from <paramref name="From"/> on.</param>
/// <param name="Note">What else the page said that the meter should be read with.</param>
internal sealed record CatalogPricing(
    decimal? Input = null,
    decimal? Output = null,
    decimal? CacheRead = null,
    decimal? CacheWrite5m = null,
    decimal? CacheWrite1h = null,
    string? Currency = null,
    string? AsOf = null,
    string? Source = null,
    bool? Free = null,
    CatalogPriceTier? LongContext = null,
    CatalogOffPeak? OffPeak = null,
    string? From = null,
    string? Until = null,
    string? Note = null);
