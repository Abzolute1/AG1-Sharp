using Ag1.Host.Providers.Catalog;

namespace Ag1.Host.Providers;

/// <summary>A model server the Host found on this PC (provider setup of 2026-12-03).</summary>
/// <param name="Server">Its kind, as the catalog states it.</param>
/// <param name="Origin">Where it answered: <c>http://127.0.0.1:</c> and its port.</param>
/// <param name="Port">Its port.</param>
/// <param name="Models">What it serves, as it said.</param>
/// <param name="DisplayName">
/// The name of the program that answered, when it is one alike to the kind rather than the kind itself (2026-12-10); null for the kind.
/// </param>
internal sealed record FoundServer(CatalogLocalServer Server, string Origin, int Port, IReadOnlyList<FoundModel> Models, string? DisplayName = null)
{
    /// <summary>Its provider id: <c>local-</c>, its kind and its port.</summary>
    public string ProviderId => ProfileIds.ForServer(Server.Kind, Port);
}
