using Ag1.Contracts.Ipc;
using Ag1.Contracts.Model;
using Ag1.Domain.Ids;
using Ag1.Domain.Providers;

namespace Ag1.Host.Providers;

/// <summary>
/// The answer of <c>model.list</c> (plan revision 86, design notes C31; audit 2026-12-02, P1): what each profile
/// states, never its key's reference, and the one in use for a session or for new sessions.
/// </summary>
internal static class ModelList
{
    /// <summary>
    /// The profiles of <paramref name="view"/>; <paramref name="inUse"/> with its <paramref name="effort"/>; the model a self-hosted
    /// server in use serves when it said (C34).
    /// </summary>
    public static ModelListBody Of(CatalogView view, ProviderProfile? inUse, ModelEffort effort, SessionId? session = null, string? served = null, IReadOnlyDictionary<string, bool>? shown = null)
    {
        ArgumentNullException.ThrowIfNull(view);
        IReadOnlyDictionary<string, bool> owners = shown ?? new Dictionary<string, bool>(StringComparer.Ordinal);
        // Substitute only effective limits. Do not change what is saved, or attach a response to a replacement endpoint.
        bool Current(CatalogEntry entry) => inUse is not null
            && string.Equals(entry.Profile.Id, inUse.Id, StringComparison.Ordinal)
            && entry.Profile.BaseUrl == inUse.BaseUrl && string.Equals(entry.Profile.Model, inUse.Model, StringComparison.Ordinal);
        CatalogEntry[] entries = [.. view.Profiles.Select(entry => Current(entry)
            ? entry with { Profile = entry.Profile with { ContextWindow = inUse!.ContextWindow, MaxOutputTokens = inUse.MaxOutputTokens } } : entry)];
        return new ModelListBody(
            [.. entries.Select(entry => Describe(entry, Current(entry) ? served : null))],
            inUse?.Id,
            view.Default,
            session,
            inUse is null ? null : ModelEffortWords.Word(effort),
            view.Fixed ? true : null,
            view.Problem,
            [.. entries.Select(entry => ModelInfos.Of(entry, view.FactsOf(entry.Profile.Id), owners) is var info && Agents.UltraOffer.Offered(info, entry.Profile) ? info with { Ultra = true } : info)]);
    }

    private static ModelProfileBody Describe(CatalogEntry entry, string? served)
    {
        ProviderProfile profile = entry.Profile;
        return new ModelProfileBody(
            profile.Id,
            ModelProtocols.Of(profile.Protocol),
            profile.Model,
            profile.ContextWindow,
            profile.MaxOutputTokens,
            profile.Local,
            profile.Origin,
            profile.SecretRef is not null,
            profile.EffectivePrefillTimeoutMs,
            profile.EffectiveIdleTimeoutMs,
            profile.Effort,
            served,
            profile.Private ? true : null,
            entry.BuiltIn ? true : null);
    }
}
