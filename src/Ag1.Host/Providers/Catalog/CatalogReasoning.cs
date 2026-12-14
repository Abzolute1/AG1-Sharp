namespace Ag1.Host.Providers.Catalog;

/// <summary>A model's reasoning control.</summary>
/// <param name="Kind"><c>effort</c>, <c>toggle+effort</c>, <c>level</c> or <c>unknown</c>.</param>
/// <param name="Request">Where the level goes in a request, and on which wire; null when unknown.</param>
/// <param name="Levels">Every level, lowest first; null when unknown.</param>
/// <param name="Default">The level the model uses when none is sent; null when unknown.</param>
/// <param name="AlwaysOn">Whether its reasoning cannot be turned off; null when unknown.</param>
/// <param name="Rejected">Values the provider refuses.</param>
/// <param name="Constraints">Rules on combining the level with other settings, in words.</param>
/// <param name="Continuity">What of its reasoning must be carried back with the history.</param>
/// <param name="Unknown">What was unknown or inferred, in words.</param>
internal sealed record CatalogReasoning(
    string Kind,
    CatalogRequest? Request = null,
    IReadOnlyList<CatalogLevel>? Levels = null,
    string? Default = null,
    bool? AlwaysOn = null,
    IReadOnlyList<string>? Rejected = null,
    IReadOnlyList<string>? Constraints = null,
    CatalogContinuity? Continuity = null,
    IReadOnlyList<string>? Unknown = null);
