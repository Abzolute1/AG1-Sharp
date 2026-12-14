using Ag1.Domain.Providers;
using Ag1.Host.Providers;

namespace Ag1.LiveSmoke;

/// <summary>
/// The small-window profile of scenarios h and i in the owner's provider store of the gate's own data folder (<c>providers.json</c>),
/// written before the gate's Host starts and taken out again when it has stopped. <c>model.add</c> cannot write it: a profile it
/// adds always lets a refusal fall back to another model, which the gate never allows. The profile is checked as the gate's own
/// profile is (<see cref="GuardRails.Check(ProviderProfile, GateSettings)"/>), and every request it makes still passes the guard.
/// </summary>
internal static class SmallWindowStore
{
    /// <summary>Puts the profile into the store of <paramref name="dataDirectory"/>, keeping whatever else the store holds.</summary>
    /// <returns>Why it was not put, or null.</returns>
    public static string? Put(GateSettings settings, string dataDirectory)
    {
        ProviderProfile profile = GuardRails.Profile(settings, GateLimits.SmallWindowProfile, GateLimits.SmallWindow);
        if (GuardRails.Check(profile, settings) is { } wrong)
        {
            return wrong;
        }

        var store = new ModelStore(dataDirectory);
        (IReadOnlyList<ProviderProfile> owned, string? defaultId, string? problem) = store.Profiles();
        if (problem is not null)
        {
            return "the gate's provider store cannot be read: " + problem;
        }

        store.WriteProfiles([.. owned.Where(static one => !string.Equals(one.Id, GateLimits.SmallWindowProfile, StringComparison.Ordinal)), profile], defaultId);
        return null;
    }

    /// <summary>Takes the profile out of the store of <paramref name="dataDirectory"/> again.</summary>
    public static void Remove(string dataDirectory)
    {
        var store = new ModelStore(dataDirectory);
        (IReadOnlyList<ProviderProfile> owned, string? defaultId, string? problem) = store.Profiles();
        if (problem is null && owned.Any(static one => string.Equals(one.Id, GateLimits.SmallWindowProfile, StringComparison.Ordinal)))
        {
            store.WriteProfiles([.. owned.Where(static one => !string.Equals(one.Id, GateLimits.SmallWindowProfile, StringComparison.Ordinal))], defaultId);
        }
    }
}
