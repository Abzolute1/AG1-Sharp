namespace Ag1.Host.Providers.Catalog;

/// <summary>Where a reasoning level goes in a request.</summary>
/// <param name="Wire">The wire the path belongs to: <c>anthropic</c>, <c>chat</c>, <c>responses</c> or <c>gemini</c>.</param>
/// <param name="Effort">The dotted member that carries the level.</param>
/// <param name="Toggle">The dotted member that turns reasoning on and off; null when there is none or it is unknown.</param>
/// <param name="ToggleOn">Its value for on.</param>
/// <param name="ToggleOff">Its value for off.</param>
internal sealed record CatalogRequest(string Wire, string? Effort, string? Toggle = null, string? ToggleOn = null, string? ToggleOff = null);
