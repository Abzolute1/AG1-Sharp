using Ag1.Host.Egress;
using Ag1.Host.Providers;
using Ag1.Host.Providers.Catalog;
using Ag1.Security.Windows.Secrets;

namespace Ag1.Host;

/// <summary>Provider discovery and connection setup share the same egress restrictions and staging vault.</summary>
internal static class ProviderWiring
{
    public static (ProviderDirectory Directory, ProviderEgress Egress, StagingVault Staging) Build(
        HostOptions options, HostComposition? composition, ProviderComposition? providers, WindowsVault vault, ProviderPool pool, ModelCatalog models, TimeProvider time)
    {
        // A key the owner is setting is checked before it is stored, through the same egress, staged in memory (provider setup of
        // 2026-12-03). The servers on this PC are looked for at the catalog's ports by the installed Host, at a test's by a test's.
        var staging = new StagingVault(providers?.Vault ?? vault);
        IReadOnlyList<LocalCandidate> candidates = CandidatesOf(composition, providers);
        ProviderEgress hostEgress = ConnectionWiring.ProviderEgressOf(options, providers, staging, time, (origin, isPrivate) => models.Owns(origin, isPrivate) || (!isPrivate && candidates.Any(candidate => string.Equals(candidate.Origin, origin, StringComparison.Ordinal))), pool);
        var directory = new ProviderDirectory(ShippedCatalog.Shipped, new ProviderStateStore(options.DataDirectory), vault, hostEgress, time, candidates.Count == 0 ? null : new LocalDetector(hostEgress, time, candidates), HostProvider.BuiltIn, readLists: providers is null)
        {
            Staging = staging,
        };
        return (directory, hostEgress, staging);
    }

    /// <summary>
    /// Where the Host looks for model servers on this PC: the installed Host at every kind's default ports of the catalog; a test's
    /// Host only where its composition says, so that no test reaches a server the owner runs.
    /// </summary>
    private static IReadOnlyList<LocalCandidate> CandidatesOf(HostComposition? composition, ProviderComposition? providers)
    {
        if (composition is null && providers is null)
        {
            return LocalDetector.Defaults(ShippedCatalog.Shipped.Local);
        }

        return [.. (providers?.Detect ?? []).Select(static pair => (Server: ShippedCatalog.Shipped.Local.Servers.FirstOrDefault(server => string.Equals(server.Kind, pair.Key, StringComparison.Ordinal)), Origin: new Uri(pair.Value)))
            .Where(static found => found.Server is not null)
            .Select(static found => new LocalCandidate(found.Server!, found.Origin.GetLeftPart(UriPartial.Authority), found.Origin.Port))];
    }
}
