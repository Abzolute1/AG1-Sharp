using Ag1.Domain.Providers;
using Ag1.Host.Providers.Catalog;

namespace Ag1.Host.Providers;

/// <summary>
/// What the Host knows of one model after the merge (provider setup of 2026-12-03): the provider's list decides that it exists, the
/// catalog gives its reasoning control and its replay rule, and levels or prices the provider reports at run time win.
/// </summary>
/// <param name="ProviderId">Its provider's id.</param>
/// <param name="Model">Its id at the provider.</param>
/// <param name="DisplayName">Its name for a person.</param>
/// <param name="ContextWindow">Its window; null when unknown.</param>
/// <param name="MaxOutputTokens">Its output limit; null when unknown.</param>
/// <param name="Tools">Whether it takes tools; null when unknown.</param>
/// <param name="Vision">Whether it takes images; null when unknown.</param>
/// <param name="Kind">Its reasoning kind, as <see cref="Contracts.Ipc.ProviderWords"/> words it.</param>
/// <param name="Levels">Every level it has, lowest first, with labels.</param>
/// <param name="Default">Its default level; null when unknown.</param>
/// <param name="AlwaysOn">Whether its reasoning cannot be turned off; null when unknown.</param>
/// <param name="Controllable">Whether this build sends a level for it.</param>
/// <param name="ReasoningNote">Why its levels are not controllable, or where they came from; null for nothing to say.</param>
/// <param name="Wire">What its requests carry of reasoning: the member and levels, or nothing.</param>
/// <param name="Support">Its support word.</param>
/// <param name="SupportNote">What that means; null for ready.</param>
/// <param name="ShownByDefault">Whether the picker offers it before the owner says otherwise.</param>
/// <param name="Pricing">Its prices; null when unknown.</param>
/// <param name="Known">Whether the catalog knows it.</param>
/// <param name="Price">What the cost meter prices its requests at; null when its price is not known (2026-12-03).</param>
internal sealed record ModelFacts(
    string ProviderId,
    string Model,
    string DisplayName,
    int? ContextWindow,
    int? MaxOutputTokens,
    bool? Tools,
    bool? Vision,
    string Kind,
    IReadOnlyList<CatalogLevel> Levels,
    string? Default,
    bool? AlwaysOn,
    bool Controllable,
    string? ReasoningNote,
    ReasoningWire Wire,
    string Support,
    string? SupportNote,
    bool ShownByDefault,
    CatalogPricing? Pricing,
    bool Known,
    Ag1.Domain.Providers.Pricing.ModelPrice? Price = null)
{
    /// <summary>The levels a session may choose: those the wire sends.</summary>
    public IReadOnlyList<string> Choosable => Wire.EffortPath is null ? [] : Wire.Levels;
}
