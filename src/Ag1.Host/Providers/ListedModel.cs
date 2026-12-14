using Ag1.Host.Providers.Catalog;

namespace Ag1.Host.Providers;

/// <summary>
/// One model as a provider's own list named it for a key (provider setup of 2026-12-03), cleaned: an id of printable ASCII, a short
/// name without control characters, numbers within a profile's bounds, level words only. Untrusted: it is shown and merged by the
/// catalog's rules, never interpreted.
/// </summary>
/// <param name="Id">Its id at the provider.</param>
/// <param name="DisplayName">Its name, when the list gives one.</param>
/// <param name="ContextWindow">Its window, when the list gives one.</param>
/// <param name="MaxOutputTokens">Its output limit, when the list gives one.</param>
/// <param name="Levels">Its reasoning levels, when the list gives them: these win over the catalog's.</param>
/// <param name="DefaultLevel">Its default level, when the list gives one.</param>
/// <param name="Pricing">Its prices per million tokens, when the list gives them: these win over the catalog's.</param>
internal sealed record ListedModel(
    string Id,
    string? DisplayName = null,
    int? ContextWindow = null,
    int? MaxOutputTokens = null,
    IReadOnlyList<string>? Levels = null,
    string? DefaultLevel = null,
    CatalogPricing? Pricing = null);
