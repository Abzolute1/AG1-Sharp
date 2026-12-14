using Ag1.Host.Egress;

namespace Ag1.LiveSmoke;

/// <summary>
/// What the gate's Host reaches the provider through, and where its contained executables are. <see cref="Live"/> is the installed
/// Host's own: the system's resolver and the real connector, TLS to the API. Only a test builds another one, with a loopback fixture
/// server behind the connector: there is no switch on the command line that leads anywhere but <see cref="Live"/>.
/// </summary>
/// <param name="Resolver">Names to addresses.</param>
/// <param name="Connector">A checked address to a stream.</param>
/// <param name="ContainedDirectory">The folder of <c>ag1s-toolhost.exe</c> and <c>ag1s-probe.exe</c>.</param>
/// <param name="Time">The clock.</param>
/// <param name="Offline">Whether this rig reaches a fixture instead of the API, as the transcript records.</param>
/// <param name="WebConnector">
/// Only in a test: where the Host's web egress (<c>web_fetch</c>) connects, with <paramref name="Resolver"/> resolving its names; null
/// for the installed Host's own, the system's resolver and TLS.
/// </param>
/// <param name="Containers">
/// Only in a test: the containers the gate's workspaces run in, leased from the tests' pool so that a test run starts no container
/// that never ran before (2026-12-03); null for the installed Host's own, named by the granted folders.
/// </param>
internal sealed record GateRig(IEgressResolver Resolver, IProviderConnector Connector, string ContainedDirectory, TimeProvider Time, bool Offline, IEgressConnector? WebConnector = null, Ag1.Domain.Containment.IContainerNames? Containers = null)
{
    /// <summary>The real network, and the executables this program's build put beside it.</summary>
    public static GateRig Live() => new(new SystemResolver(), new ProviderConnector(), Path.Combine(AppContext.BaseDirectory, "probe"), TimeProvider.System, Offline: false);
}
