using Ag1.Contracts.Ipc;
using Ag1.Domain.Ids;
using Ag1.Domain.Providers;
using Ag1.Host.Providers;

namespace Ag1.Host.Agents;

/// <summary>
/// Where Ultra is offered (parallel subagents of 2026-12-03): Ultra is no setting of any provider but the harness running more agents,
/// so it is offered for a model in the cloud that takes tools and has the extra high reasoning level, as the catalog states them. A
/// model on this PC or on the owner's own network never offers it: its switch is not shown at all.
/// </summary>
internal static class UltraOffer
{
    /// <summary>The reasoning level a model offering Ultra has, as the catalog names it.</summary>
    public const string Level = "xhigh";

    /// <summary>Whether a model of <paramref name="info"/>, reached as <paramref name="profile"/> says, offers Ultra.</summary>
    public static bool Offered(ModelInfoBody info, ProviderProfile profile) =>
        !profile.SelfHosted && info.Tools != false && info.Reasoning.Levels.Any(static level => string.Equals(level.Value, Level, StringComparison.Ordinal));

    /// <summary>Whether <paramref name="profile"/>, as <paramref name="catalog"/> knows it, offers Ultra.</summary>
    public static bool Offered(ModelCatalog catalog, ProviderProfile profile)
    {
        CatalogView view = catalog.View();
        return !profile.SelfHosted
            && view.Profiles.FirstOrDefault(entry => string.Equals(entry.Profile.Id, profile.Id, StringComparison.Ordinal)) is { } entry
            && Offered(ModelInfos.Of(entry, view.FactsOf(profile.Id), new Dictionary<string, bool>(StringComparer.Ordinal)), profile);
    }

    /// <summary>Whether the model of <paramref name="session"/> offers Ultra now; false when it has none.</summary>
    public static bool Offered(ModelCatalog catalog, SessionId session) =>
        catalog.For(session).Profile is { } profile && Offered(catalog, profile);
}
