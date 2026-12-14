namespace Ag1.Host.Providers.Catalog;

/// <summary>
/// A program that answers a kind's paths without being it (2026-12-10): it is found as the kind, and is told apart by what it says of
/// itself. It is shown under its own name and may give, where it says them, facts the kind gives elsewhere or not at all. The provider
/// id and the profile stay the kind's, so a session's choice of either stays the same choice.
/// </summary>
/// <param name="DisplayName">Its name for a person.</param>
/// <param name="Is">How it is told apart from the kind.</param>
/// <param name="LevelsInTemplate">
/// Where its model's template lists the reasoning levels, read only when it lists none of its own; null when not looked for.
/// </param>
/// <param name="Family">Where it says its model's family, for a model whose file is no library model's; null when it does not.</param>
internal sealed record CatalogAlike(string DisplayName, CatalogIdentity Is, CatalogTemplateLevels? LevelsInTemplate = null, CatalogLookup? Family = null);
