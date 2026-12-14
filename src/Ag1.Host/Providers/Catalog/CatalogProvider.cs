namespace Ag1.Host.Providers.Catalog;

/// <summary>
/// One provider as the shipped catalog states it (provider setup of 2026-12-03; research notes).
/// Null means unknown, and is never sent; <see cref="Unknown"/> lists what was unknown or only inferred when it was written.
/// </summary>
/// <param name="Id">The provider's id: lower-case letters, digits and '-'. Also the vault name of its key, under the kind <c>provider</c>.</param>
/// <param name="DisplayName">Its name for a person.</param>
/// <param name="Kind"><c>cloud</c>, or <c>address</c> for the owner's own OpenAI-compatible endpoint.</param>
/// <param name="BaseUrl">Its base URL, https on 443; null for an address, whose URL the owner gives.</param>
/// <param name="Wire">The wire this build talks to it on: <c>anthropic</c> or <c>chat</c>; <c>gemini</c> or <c>responses</c> while that adapter is planned.</param>
/// <param name="ChatPath">The path of Chat Completions under the base URL, for the <c>chat</c> wire.</param>
/// <param name="Auth">How the key is sent.</param>
/// <param name="Listing">Its models endpoint and how to read it; null when it has none known.</param>
/// <param name="PreferredModel">The model new sessions take when this provider is the first one connected and the owner chose none.</param>
/// <param name="UnlistedSupport">The support of a model its list names and the catalog does not: <c>ready</c>, <c>limited</c> or <c>planned</c>.</param>
/// <param name="UnlistedNote">What that support means, in a sentence; null for ready.</param>
/// <param name="ShowUnlisted">Whether a model the catalog does not know is offered in the picker before the owner turns it on.</param>
/// <param name="Caching">How it caches prompts, as multipliers of the input price; null when unknown.</param>
/// <param name="PricingFromModelsEndpoint">Where its models endpoint gives prices; null when it gives none known.</param>
/// <param name="Note">What a person should know about it; null for nothing.</param>
/// <param name="Unknown">What was unknown or inferred when the entry was written, in words.</param>
internal sealed record CatalogProvider(
    string Id,
    string DisplayName,
    string Kind,
    string? BaseUrl,
    string Wire,
    string? ChatPath,
    CatalogAuth Auth,
    CatalogListing? Listing,
    string? PreferredModel,
    string UnlistedSupport,
    string? UnlistedNote,
    bool ShowUnlisted,
    CatalogCaching? Caching = null,
    CatalogPricingMap? PricingFromModelsEndpoint = null,
    string? Note = null,
    IReadOnlyList<string>? Unknown = null);
