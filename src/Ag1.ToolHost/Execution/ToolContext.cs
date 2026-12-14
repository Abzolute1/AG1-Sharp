using Ag1.Contracts.Ipc;
using Ag1.Domain.Ids;
using Ag1.Domain.Primitives;
using Ag1.Security.Windows.Paths;

namespace Ag1.ToolHost.Execution;

/// <summary>What a tool run is given: the workspace, the tool host's configuration, where output goes, and its bounds.</summary>
/// <param name="Workspace">The granted workspace, opened once for the life of the process.</param>
/// <param name="Config">The configuration the Host started this tool host with.</param>
/// <param name="Output">The run's output streams.</param>
/// <param name="TimeoutMs">How long the run may take.</param>
/// <param name="ResultBudgetBytes">The most bytes of result the model will be shown.</param>
/// <param name="Time">The clock.</param>
/// <param name="Cancelled">Cancelled when the Host withdraws the call, as distinct from the call running out of time.</param>
/// <param name="Egress">
/// The way to ask the Host for a request to the network (design spec §7.6). The Host answers it only for an
/// operation of a tool in tier T3 with an egress path; null where there is no channel to the Host.
/// </param>
/// <param name="Operation">The operation the call runs for, which a request to the Host names.</param>
internal sealed record ToolContext(
    WorkspaceHandle Workspace,
    ToolHostConfig Config,
    OutputStreams Output,
    int TimeoutMs,
    int ResultBudgetBytes,
    TimeProvider Time,
    CancellationToken Cancelled,
    IEgressChannel? Egress = null,
    OperationId Operation = default)
{
    /// <summary>The digest of exactly what the call may start, as the Host bound it (plan revision 29).</summary>
    public Sha256Digest? CommandDigest { get; init; }
}
