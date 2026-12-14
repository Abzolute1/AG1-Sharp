namespace Ag1.Host.Providers.Catalog;

/// <summary>The kinds of model server the Host looks for on this PC, as the shipped catalog states them.</summary>
/// <param name="Version">The format's version: 1.</param>
/// <param name="FallbackContextWindow">The window a found model is given when its server does not say.</param>
/// <param name="FallbackMaxOutputTokens">The output limit it is given then.</param>
/// <param name="Servers">The kinds, in the order they are preferred.</param>
internal sealed record CatalogLocalFile(int Version, int FallbackContextWindow, int FallbackMaxOutputTokens, IReadOnlyList<CatalogLocalServer> Servers);
