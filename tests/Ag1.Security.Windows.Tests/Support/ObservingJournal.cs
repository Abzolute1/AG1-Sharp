using Ag1.Domain.Authority;
using Ag1.Domain.Containment;
using Ag1.Domain.Ids;
using Ag1.Domain.Ports;

namespace Ag1.Security.Windows.Tests.Support;

/// <summary>
/// The containment journal with a test standing in front of it: every call goes to the real journal, and a test can
/// look at the world at the moment a launch's exit is about to be journaled.
/// </summary>
internal sealed class ObservingJournal(IContainmentJournal inner, Action beforeExited) : IContainmentJournal
{
    public ValueTask WorkspaceGrantedAsync(WorkspaceGrant grant, IReadOnlyList<string> traverseFolders, int hardLinkedFiles, ControlConsumption? consumption, CancellationToken cancellationToken) =>
        inner.WorkspaceGrantedAsync(grant, traverseFolders, hardLinkedFiles, consumption, cancellationToken);

    public ValueTask WorkspaceVerifiedAsync(WorkspaceGrant grant, CancellationToken cancellationToken) =>
        inner.WorkspaceVerifiedAsync(grant, cancellationToken);

    public ValueTask<IReadOnlyList<WorkspaceGrant>> PendingWorkspaceGrantsAsync(CancellationToken cancellationToken) =>
        inner.PendingWorkspaceGrantsAsync(cancellationToken);

    public ValueTask WorkspaceRevokedAsync(WorkspaceId workspaceId, CancellationToken cancellationToken) =>
        inner.WorkspaceRevokedAsync(workspaceId, cancellationToken);

    public ValueTask ToolchainGrantedAsync(ToolchainGrant grant, IReadOnlyList<string> traverseFolders, ControlConsumption? consumption, CancellationToken cancellationToken) =>
        inner.ToolchainGrantedAsync(grant, traverseFolders, consumption, cancellationToken);

    public ValueTask ToolchainRevokedAsync(ToolchainGrant grant, WorkspaceId stream, ControlConsumption? consumption, CancellationToken cancellationToken) =>
        inner.ToolchainRevokedAsync(grant, stream, consumption, cancellationToken);

    public ValueTask<EventId> LaunchedAsync(LaunchRequest request, LaunchReceipt receipt, CancellationToken cancellationToken) =>
        inner.LaunchedAsync(request, receipt, cancellationToken);

    public ValueTask ExitedAsync(WorkspaceId workspaceId, EventId launched, int pid, ContainedExit exit, CancellationToken cancellationToken)
    {
        beforeExited();
        return inner.ExitedAsync(workspaceId, launched, pid, exit, cancellationToken);
    }

    public ValueTask<IReadOnlyList<WorkspaceGrant>> ActiveWorkspaceGrantsAsync(CancellationToken cancellationToken) =>
        inner.ActiveWorkspaceGrantsAsync(cancellationToken);

    public ValueTask<IReadOnlyList<ToolchainGrant>> ActiveToolchainGrantsAsync(CancellationToken cancellationToken) =>
        inner.ActiveToolchainGrantsAsync(cancellationToken);
}
