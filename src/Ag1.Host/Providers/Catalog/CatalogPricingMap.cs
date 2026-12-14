namespace Ag1.Host.Providers.Catalog;

/// <summary>Where a models endpoint gives prices, as dotted paths within an element; each price is per <see cref="PerTokens"/> tokens there.</summary>
/// <param name="Input">Input tokens.</param>
/// <param name="Output">Output tokens.</param>
/// <param name="CacheRead">Cached input tokens read.</param>
/// <param name="CacheWrite5m">Input tokens written to a five-minute cache.</param>
/// <param name="CacheWrite1h">Input tokens written to a one-hour cache.</param>
/// <param name="Currency">The currency of the prices, an ISO 4217 code.</param>
/// <param name="PerTokens">How many tokens a listed price is for: 1 for a price per token, 1,000,000 per million.</param>
internal sealed record CatalogPricingMap(string? Input, string? Output, string? CacheRead, string? CacheWrite5m, string? CacheWrite1h, string Currency, decimal PerTokens);
