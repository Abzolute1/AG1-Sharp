using System.Security.Cryptography;
using System.Text;
using Ag1.Contracts.Ipc;
using Ag1.Domain.Errors;
using Ag1.Host.Providers.Catalog;

namespace Ag1.Host.Providers;

/// <summary>Derive a stable profile and vault namespace from the complete API root, including its case-sensitive path.</summary>
internal static class CustomServers
{
    internal const string Template = "openai-compatible";
    private const string Prefix = "server-";

    public static string Root(Uri url) => url.AbsoluteUri.TrimEnd('/');

    public static string Id(Uri url) => Prefix + Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(Root(url))))[..32];

    public static bool Named(string id) => id.StartsWith(Prefix, StringComparison.Ordinal);

    public static CatalogFile? Find(ShippedCatalog catalog, ProviderStateStore store, string id)
    {
        if (!Named(id))
        {
            return catalog.Find(id);
        }

        return Uri.TryCreate(store.Get(id).BaseUrl, UriKind.Absolute, out Uri? url) &&
            string.Equals(Id(url), id, StringComparison.Ordinal) ? FileFor(catalog, url, id) : null;
    }

    public static IEnumerable<CatalogFile> All(ShippedCatalog catalog, ProviderStateStore store)
    {
        foreach (CatalogFile file in catalog.Files)
        {
            yield return file;
        }

        foreach (string id in store.ServerIds())
        {
            if (Find(catalog, store, id) is { } file)
            {
                yield return file;
            }
        }
    }

    public static CatalogProvider ForSave(ShippedCatalog catalog, ProviderStateStore store, string requested, Uri url)
    {
        string id = Id(url);
        bool legacy = Uri.TryCreate(store.Get(Template).BaseUrl, UriKind.Absolute, out Uri? prior)
            && string.Equals(Root(prior), Root(url), StringComparison.Ordinal);
        if (legacy)
        {
            id = Template;
        }

        if (string.Equals(requested, ProviderWords.AddServer, StringComparison.Ordinal))
        {
            if (legacy || store.Get(id).BaseUrl is not null)
            {
                throw new Ag1Exception(ErrorCodes.ProviderProfileInvalid, "That server is already connected. Refresh Models before updating its key.");
            }
        }
        else if (!string.Equals(requested, id, StringComparison.Ordinal) && !string.Equals(requested, Template, StringComparison.Ordinal))
        {
            throw new Ag1Exception(ErrorCodes.ProviderProfileInvalid, "This server belongs to a different address. Add the new address separately.");
        }

        return FileFor(catalog, url, id).Provider;
    }

    private static CatalogFile FileFor(ShippedCatalog catalog, Uri url, string id)
    {
        CatalogFile file = catalog.Find(Template)!;
        return file with { Provider = file.Provider with { Id = id, DisplayName = Root(url), Note = null } };
    }
}
