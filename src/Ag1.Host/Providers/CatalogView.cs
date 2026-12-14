using Ag1.Domain.Providers;

namespace Ag1.Host.Providers;

/// <summary>What the catalog holds at one moment.</summary>
/// <param name="Profiles">The profiles, in order.</param>
/// <param name="Default">The default of new sessions; null for none.</param>
/// <param name="Fixed">Whether <c>AG1S_PROVIDER</c> or a test fixes the default.</param>
/// <param name="Problem">What is wrong with the owner's store; null when it is fine.</param>
/// <param name="Facts">What the picker knows of each profile, by its id (provider setup of 2026-12-03); null for none.</param>
/// <param name="Directory">The providers as the directory knew them; null without one.</param>
internal sealed record CatalogView(IReadOnlyList<CatalogEntry> Profiles, string? Default, bool Fixed, string? Problem, IReadOnlyDictionary<string, EntryFacts>? Facts = null, DirectorySnapshot? Directory = null)
{
    /// <summary>The profile <paramref name="id"/> names, or null.</summary>
    public ProviderProfile? Find(string id) => Profiles.FirstOrDefault(entry => string.Equals(entry.Profile.Id, id, StringComparison.Ordinal))?.Profile;

    /// <summary>What the picker knows of profile <paramref name="id"/>; facts of the owner's own words when there are none.</summary>
    public EntryFacts FactsOf(string id) => Facts is not null && Facts.TryGetValue(id, out EntryFacts? facts) ? facts : new EntryFacts(null, Available: true, Wired: false);
}
