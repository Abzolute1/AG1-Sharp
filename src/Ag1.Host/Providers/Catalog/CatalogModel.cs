namespace Ag1.Host.Providers.Catalog;

/// <summary>One model as the shipped catalog states it; null means unknown.</summary>
/// <param name="Id">The model's id at the provider. Data only: no model id is in code.</param>
/// <param name="DisplayName">Its name for a person.</param>
/// <param name="ContextWindow">Its context window in tokens.</param>
/// <param name="MaxOutputTokens">Its output limit in tokens.</param>
/// <param name="Tools">Whether it takes tools.</param>
/// <param name="Vision">Whether it takes images.</param>
/// <param name="Reasoning">Its reasoning control.</param>
/// <param name="Support"><c>ready</c>, <c>limited</c> or <c>planned</c>, on the wire this build uses for its provider.</param>
/// <param name="SupportNote">What that means, in a sentence; null for ready.</param>
/// <param name="Shown">Whether the picker offers it before the owner says otherwise.</param>
/// <param name="Pricing">Its prices, only as a source states them; null when none does.</param>
/// <param name="Caching">How its caching differs from its provider's; null when it does not, or is unknown.</param>
/// <param name="PricingLater">Its prices from a later day on, when its provider has announced a change (cost meter of 2026-12-03).</param>
internal sealed record CatalogModel(
    string Id,
    string DisplayName,
    int? ContextWindow,
    int? MaxOutputTokens,
    bool? Tools,
    bool? Vision,
    CatalogReasoning Reasoning,
    string Support,
    string? SupportNote,
    bool Shown,
    CatalogPricing? Pricing = null,
    CatalogCaching? Caching = null,
    IReadOnlyList<CatalogPricing>? PricingLater = null);
