namespace Ag1.Host.Providers.Catalog;

/// <summary>How a provider caches prompts, as multipliers of the input price; every null is unknown.</summary>
/// <param name="Mode"><c>opt-in</c>, <c>implicit</c>, <c>automatic</c> or <c>passthrough</c>.</param>
/// <param name="ReadMultiplier">What a cached input token costs, as a multiple of an input token.</param>
/// <param name="Write5mMultiplier">What writing to a five-minute cache costs, as such a multiple.</param>
/// <param name="Write1hMultiplier">What writing to a one-hour cache costs, as such a multiple.</param>
/// <param name="MinTokens">The shortest prefix that is cached.</param>
/// <param name="Note">What else the research recorded.</param>
internal sealed record CatalogCaching(string? Mode = null, decimal? ReadMultiplier = null, decimal? Write5mMultiplier = null, decimal? Write1hMultiplier = null, int? MinTokens = null, string? Note = null);
