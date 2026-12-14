using Ag1.Domain.Authority;
using Ag1.Domain.Containment;
using Ag1.Domain.Ids;

namespace Ag1.Domain.Ports;

/// <summary>
/// The durable record of grants and contained launches, on the stream of the workspace they belong to. The
/// containment adapter writes through this port so that it does not depend on the journal's event contracts.
/// </summary>
public interface IContainmentJournal
{
    /// <summary>
    /// Records <c>workspace.granted</c> at the stage <c>pending</c>, before the directory's access list is changed (audit
    /// 2026-12-02, C7), with the folders above it that get the traverse entry (W) and how many of its files are hard-linked
    /// and get a deny entry (C3); with <paramref name="consumption"/>, the host-control approval's
    /// <c>approval.control_consumed</c> first, in the same batch (P3.5 batch 3, S-P3-28).
    /// </summary>
    ValueTask WorkspaceGrantedAsync(WorkspaceGrant grant, IReadOnlyList<string> traverseFolders, int hardLinkedFiles, ControlConsumption? consumption, CancellationToken cancellationToken);

    /// <summary>Records <c>workspace.granted</c> at the stage <c>verified</c>: the pending grant was proven from inside a container.</summary>
    ValueTask WorkspaceVerifiedAsync(WorkspaceGrant grant, CancellationToken cancellationToken);

    /// <summary>
    /// The active workspace grants whose last record is still <c>pending</c>: they were never proven, and the Host rolls them
    /// back when it starts (audit 2026-12-02, C7).
    /// </summary>
    ValueTask<IReadOnlyList<WorkspaceGrant>> PendingWorkspaceGrantsAsync(CancellationToken cancellationToken);

    /// <summary>Records <c>workspace.revoked</c>.</summary>
    ValueTask WorkspaceRevokedAsync(WorkspaceId workspaceId, CancellationToken cancellationToken);

    /// <summary>
    /// Records <c>toolchain.granted</c> on the stream of <see cref="ToolchainGrant.RequestedFor"/>; with
    /// <paramref name="consumption"/>, the owner's approval is spent first, in the same batch (audit 2026-12-02, C4).
    /// </summary>
    /// <remarks>The folders above it that get the traverse entry are recorded with it (audit 2026-12-02, W).</remarks>
    ValueTask ToolchainGrantedAsync(ToolchainGrant grant, IReadOnlyList<string> traverseFolders, ControlConsumption? consumption, CancellationToken cancellationToken);

    /// <summary>
    /// Records <c>toolchain.revoked</c> on the stream of <paramref name="stream"/>; with <paramref name="consumption"/>, the
    /// owner's approval is spent first, in the same batch.
    /// </summary>
    ValueTask ToolchainRevokedAsync(ToolchainGrant grant, WorkspaceId stream, ControlConsumption? consumption, CancellationToken cancellationToken);

    /// <summary>
    /// Records <c>containment.launched</c>. The launcher calls this while the child is still suspended and resumes
    /// it only after the call has returned, so no contained process ever runs unrecorded.
    /// </summary>
    /// <returns>The id of the recorded event, which the matching exit names as its cause.</returns>
    ValueTask<EventId> LaunchedAsync(LaunchRequest request, LaunchReceipt receipt, CancellationToken cancellationToken);

    /// <summary>Records <c>containment.exited</c> with the job's accounting.</summary>
    ValueTask ExitedAsync(WorkspaceId workspaceId, EventId launched, int pid, ContainedExit exit, CancellationToken cancellationToken);

    /// <summary>Every workspace grant that is active.</summary>
    ValueTask<IReadOnlyList<WorkspaceGrant>> ActiveWorkspaceGrantsAsync(CancellationToken cancellationToken);

    /// <summary>Every toolchain grant that is active.</summary>
    ValueTask<IReadOnlyList<ToolchainGrant>> ActiveToolchainGrantsAsync(CancellationToken cancellationToken);
}
