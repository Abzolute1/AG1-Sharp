namespace Ag1.Host.Providers;

/// <summary>
/// <c>providers.json</c> in the data folder (audit 2026-12-02, P1): the owner's provider profiles and the default of new sessions.
/// The owner writes it through <c>model.add</c>, <c>model.remove</c> and <c>model.set</c>, or by hand; the built-in profiles ship
/// in the same form. Unknown members are refused, so a misspelt one is named rather than ignored.
/// </summary>
/// <param name="Version">The format's version: 1.</param>
/// <param name="Default">The id of the profile new sessions use; null for none.</param>
/// <param name="Profiles">The owner's profiles; one with a built-in id replaces the built-in one.</param>
internal sealed record ProviderFileBody(int Version, string? Default = null, IReadOnlyList<ProfileEntry>? Profiles = null)
{
    /// <summary>The only version there is.</summary>
    public const int CurrentVersion = 1;
}
