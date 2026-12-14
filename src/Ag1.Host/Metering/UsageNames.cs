using Ag1.Host.Providers;
using Ag1.Host.Providers.Catalog;

namespace Ag1.Host.Metering;

/// <summary>
/// The names a person reads for the provider and model a usage figure is counted under (2026-12-03): the provider's and the model's
/// display names as the directory knows them (the shipped catalog, the servers found on this PC), else the shipped catalog's, else
/// the ids themselves; a self-hosted model the catalog does not know is counted under <c>local</c>, named "This PC".
/// </summary>
internal sealed class UsageNames(ShippedCatalog shipped, Func<DirectorySnapshot>? snapshot = null)
{
    /// <summary>The provider a self-hosted model the catalog does not know is counted under, and its name.</summary>
    private const string Local = "local", LocalName = "This PC";

    /// <summary>Names from the shipped catalog and <paramref name="catalog"/>'s directory, read at each call.</summary>
    public UsageNames(ModelCatalog catalog)
        : this(ShippedCatalog.Shipped, () => catalog.Directory?.Snapshot() ?? DirectorySnapshot.Empty)
    {
    }

    /// <summary>Names from the shipped catalog only.</summary>
    public static UsageNames Shipped { get; } = new(ShippedCatalog.Shipped);

    /// <summary>The names of <paramref name="provider"/> and <paramref name="model"/>, each falling back to its id.</summary>
    public (string ProviderName, string ModelName) Of(string provider, string model)
    {
        ArgumentNullException.ThrowIfNull(provider);
        ArgumentNullException.ThrowIfNull(model);
        DirectorySnapshot known = snapshot?.Invoke() ?? DirectorySnapshot.Empty;
        ProviderView? view = known.Provider(provider);
        CatalogFile? file = shipped.Find(provider);
        string providerName = view?.DisplayName ?? file?.Provider.DisplayName ?? (string.Equals(provider, Local, StringComparison.Ordinal) ? LocalName : provider);
        string? modelName = view?.Models.FirstOrDefault(one => string.Equals(one.Facts.Model, model, StringComparison.Ordinal))?.Facts.DisplayName
            ?? file?.Models?.FirstOrDefault(one => string.Equals(one.Id, model, StringComparison.Ordinal))?.DisplayName;
        return (providerName, string.IsNullOrWhiteSpace(modelName) ? model : modelName);
    }
}
