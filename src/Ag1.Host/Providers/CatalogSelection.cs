using Ag1.Contracts.Model;
using Ag1.Domain.Providers;

namespace Ag1.Host.Providers;

/// <summary>Identity, availability and effort rules used when selecting a model from the catalogue.</summary>
internal static class CatalogSelection
{
    /// <summary>
    /// The default rule (provider setup of 2026-12-03) when the owner chose none, over the models a saved key or a server found on this
    /// PC makes available (the owner's own profiles become the default only when the owner says so): the only one; else the first of
    /// <see cref="DirectorySnapshot.Preferred"/> (each connected provider's preferred model in the catalog's order, then the servers found
    /// on this PC); else the first available; else none.
    /// </summary>
    internal static string? Suggested(List<CatalogEntry> entries, Dictionary<string, EntryFacts> facts, DirectorySnapshot directory)
    {
        List<CatalogEntry> available = entries.FindAll(entry => facts[entry.Profile.Id] is { Available: true, Wired: true });
        if (available.Count <= 1)
        {
            return available.Count == 1 ? available[0].Profile.Id : null;
        }

        foreach (DirectoryModel preferred in directory.Preferred())
        {
            if (preferred.Profile is { } profile && available.Find(entry => Same(entry.Profile, profile) || Reaches(entry.Profile, profile)) is { } entry)
            {
                return entry.Profile.Id;
            }
        }

        return available[0].Profile.Id;
    }

    /// <summary>
    /// A built-in profile with the reasoning its model has in the catalog, or none for a model the catalog does not know; and, where the
    /// server on this PC serves a Qwen 4, that model's output limit and ceiling (row D-P8-105).
    /// </summary>
    internal static ProviderProfile Wired(ProviderProfile builtIn, DirectorySnapshot directory)
    {
        DirectoryModel? found = directory.Find(builtIn);
        ProviderProfile wired = builtIn with { Reasoning = found?.Facts.Wire ?? ReasoningWire.Silent };
        return builtIn.Local && found?.Profile is { OutputCeiling: { } ceiling } served ? wired with { MaxOutputTokens = served.MaxOutputTokens, OutputCeiling = ceiling } : wired;
    }

    /// <summary>Whether <paramref name="one"/> reaches the same model as <paramref name="other"/>: the same origin and model.</summary>
    internal static bool Reaches(ProviderProfile one, ProviderProfile other) =>
        string.Equals(CustomServers.Root(one.BaseUrl), CustomServers.Root(other.BaseUrl), StringComparison.Ordinal) && string.Equals(one.Model, other.Model, StringComparison.Ordinal);

    /// <summary>
    /// The effort a choice and a profile ask for. For a profile whose reasoning follows the catalog, a level of its model only: the
    /// session's, else the owner's level for new sessions of the model (<paramref name="owners"/>, 2026-12-03), else the profile's, else
    /// high where the model has it (P11), else the model's default; none when the model has no level this build sends, so that nothing
    /// is sent. A level a switch of model made invalid falls back so. Otherwise, as before the catalog: the session's, else the owner's,
    /// else the profile's, else high (P11).
    /// </summary>
    internal static ModelEffort EffortOf(string? chosen, string? owners, ProviderProfile profile, EntryFacts facts)
    {
        if (!facts.Wired)
        {
            return ModelEffortWords.TryParse(chosen, out ModelEffort own) || ModelEffortWords.TryParse(owners, out own) || ModelEffortWords.TryParse(profile.Effort, out own) ? own : ModelEffort.High;
        }

        IReadOnlyList<string> levels = facts.Choosable;
        string? level = new[] { chosen, owners, profile.Effort, "high", facts.Model?.Facts.Default }.FirstOrDefault(word => word is not null && levels.Contains(word, StringComparer.Ordinal));
        return ModelEffortWords.TryParse(level, out ModelEffort effort) ? effort : ModelEffort.None;
    }

    internal static bool Same(ProviderProfile one, ProviderProfile other) => string.Equals(one.Id, other.Id, StringComparison.Ordinal);
}
