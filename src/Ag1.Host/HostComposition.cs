using Ag1.Contracts.Tools;
using Ag1.Host.Egress;

namespace Ag1.Host;

/// <summary>
/// What a Host is composed with besides its options, when it is not the installed product: the egress probes of
/// design spec P2.6 (revision 8) run the real Kernel, Host, launcher and tier with the probe-only tool, a
/// catalog that has it, and the resolver and connector seams of §7.6, "Test seam". The installed Host is composed
/// with none: the build's catalog and tool host, the system's resolver and the TLS connector.
/// </summary>
/// <param name="Catalog">The tools the model is offered.</param>
/// <param name="ToolHostPath">The tool host executable, in the directory containers may read.</param>
/// <param name="Resolver">Names to addresses, for the egress service.</param>
/// <param name="Connector">A checked address and name to a secured stream, for the egress service.</param>
internal sealed record HostComposition(IToolCatalog Catalog, string ToolHostPath, IEgressResolver Resolver, IEgressConnector Connector);
