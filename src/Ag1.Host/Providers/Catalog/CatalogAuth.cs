namespace Ag1.Host.Providers.Catalog;

/// <summary>How a provider's key is sent.</summary>
/// <param name="Header">The header that carries it, such as <c>authorization</c>.</param>
/// <param name="Prefix">What comes before it, such as <c>Bearer </c>.</param>
/// <param name="Headers">The other headers every request carries, such as <c>anthropic-version</c>.</param>
/// <param name="Inferred">True when the scheme was inferred rather than read in the provider's documentation.</param>
internal sealed record CatalogAuth(string Header, string Prefix, IReadOnlyList<CatalogHeader>? Headers = null, bool? Inferred = null);
