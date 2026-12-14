using Ag1.Host.Mcp.Catalog;

namespace Ag1.Host.Tests.Mcp.Catalog.Support;

/// <summary>Every entry of a <see cref="CatalogStore"/>, read whole in the directory's order, for a test that looks at them all.</summary>
internal static class StoreEntries
{
    /// <summary>The store's entries in the order the directory shows them with nothing searched.</summary>
    public static async Task<IReadOnlyList<CatalogEntry>> AllAsync(CatalogStore store, CancellationToken cancellationToken)
    {
        CatalogIndex index = await store.IndexAsync(cancellationToken).ConfigureAwait(false);
        IReadOnlyList<CatalogEntry?> entries = store.TryEntries(index, index.Order) ?? throw new InvalidOperationException("The cache file changed under the index.");
        return [.. entries.Select(static entry => entry!)];
    }
}
