namespace Ag1.Host.Providers.Catalog;

/// <summary>One catalog file: a provider and the models the catalog knows of it.</summary>
/// <param name="Version">The format's version: 1.</param>
/// <param name="Provider">The provider.</param>
/// <param name="Models">Its models, in the order the picker shows them.</param>
internal sealed record CatalogFile(int Version, CatalogProvider Provider, IReadOnlyList<CatalogModel>? Models = null);
