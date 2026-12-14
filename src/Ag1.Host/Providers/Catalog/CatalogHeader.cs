namespace Ag1.Host.Providers.Catalog;

/// <summary>A header and its value.</summary>
/// <param name="Name">The header's name.</param>
/// <param name="Value">Its value.</param>
internal sealed record CatalogHeader(string Name, string Value);
