namespace Ag1.Host.Mcp.Catalog;

/// <summary>Where a configured server came from in the catalog.</summary>
/// <param name="Id">The entry.</param>
/// <param name="Version">The entry's version it was added at.</param>
/// <param name="Option">The way to connect chosen.</param>
/// <param name="Access">For a package: <c>contained</c> or <c>full</c>; null for an address.</param>
/// <param name="Installed">Where its package was installed; null for an address.</param>
internal sealed record CatalogLink(string Id, string Version, string Option, string? Access, string? Installed);
