namespace Ag1.Domain.Providers.Pricing;

/// <summary>The model a session's requests go to, as the cost meter records them (2026-12-03).</summary>
/// <param name="Provider">The provider's id in the catalog, or the profile's id when the catalog knows none.</param>
/// <param name="Model">The model's id at the provider.</param>
/// <param name="Price">Its price; null when it is not known, so that only its tokens are counted.</param>
public sealed record MeteredModel(string Provider, string Model, ModelPrice? Price);
