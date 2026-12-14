using Ag1.Domain.Authority;
using Ag1.Domain.Containment;
using Ag1.Domain.Ids;

namespace Ag1.Domain.Ports;

/// <summary>
/// Grants and revokes the directories contained processes may reach (design spec P2.4 contracts 3 and 5).
/// Every method here is a host-control action: the caller must already hold the user's approval.
/// </summary>
public interface IWorkspaceGrantStore
{
    /// <summary>
    /// Prepares a grant of <paramref name="directory"/> (P3.5 batch 3, S-P3-28): resolves it to its final path,
    /// applies the refusal list, reads its identity and chooses the workspace's id. Changes nothing.
    /// </summary>
    /// <exception cref="Errors.GrantRefusedException">The directory may not be granted.</exception>
    ValueTask<GrantPlan> PrepareGrantAsync(string directory, CancellationToken cancellationToken);

    /// <summary>
    /// Applies a prepared grant: the refusal list and the directory's identity are checked again, then the grant is
    /// journaled (with <paramref name="consumption"/> first in the same batch, when given), the access list changed
    /// and the grant verified from inside a container.
    /// </summary>
    /// <exception cref="Errors.GrantRefusedException">The directory may no longer be granted; nothing was changed.</exception>
    /// <exception cref="Errors.Ag1Exception"><c>AG1-AUT-015</c>: the directory is no longer the one that was prepared; nothing was changed.</exception>
    /// <exception cref="Errors.ContainmentException">The grant could not be applied or verified; it was rolled back.</exception>
    ValueTask<WorkspaceGrant> ApplyGrantAsync(GrantPlan plan, ControlConsumption? consumption, CancellationToken cancellationToken);

    /// <summary>
    /// Applies a prepared grant as <see cref="ApplyGrantAsync(GrantPlan, ControlConsumption?, CancellationToken)"/> does,
    /// reporting how far it has come to <paramref name="progress"/> (audit 2026-12-02, C7). Cancelling it before it is verified
    /// rolls it back. A store that cannot report progress applies the grant without reporting.
    /// </summary>
    ValueTask<WorkspaceGrant> ApplyGrantAsync(GrantPlan plan, ControlConsumption? consumption, IProgress<GrantProgress>? progress, CancellationToken cancellationToken) =>
        ApplyGrantAsync(plan, consumption, cancellationToken);


    /// <summary>Revokes a workspace: restores the root's access control, deletes its session scratch directories and its profile.</summary>
    ValueTask RevokeAsync(WorkspaceId workspaceId, CancellationToken cancellationToken);

    /// <summary>The active grant of a workspace, or null.</summary>
    ValueTask<WorkspaceGrant?> FindAsync(WorkspaceId workspaceId, CancellationToken cancellationToken);

    /// <summary>Every active workspace grant.</summary>
    ValueTask<IReadOnlyList<WorkspaceGrant>> ListAsync(CancellationToken cancellationToken);

    /// <summary>Grants read and execute on a toolchain directory outside every workspace: prepared and applied at once, without an approval.</summary>
    /// <param name="requestedFor">The workspace on whose behalf the user granted it.</param>
    /// <param name="directory">The directory.</param>
    /// <param name="cancellationToken">Cancels the call.</param>
    ValueTask<ToolchainGrant> GrantToolchainAsync(WorkspaceId requestedFor, string directory, CancellationToken cancellationToken);

    /// <summary>
    /// Prepares a toolchain grant of <paramref name="directory"/> (audit 2026-12-02, C4): resolves it to its final path,
    /// applies the toolchain refusal list, reads its identity, decides how containers will reach it and what it adds to
    /// their search path, and chooses the stream it is journaled on. Changes nothing.
    /// </summary>
    /// <exception cref="Errors.GrantRefusedException">The directory may not be granted.</exception>
    ValueTask<ToolchainGrantPlan> PrepareToolchainGrantAsync(string directory, CancellationToken cancellationToken);

    /// <summary>
    /// Applies a prepared toolchain grant: the directory is resolved and the refusal list run again, the grant journaled
    /// (with <paramref name="consumption"/> first in the same batch, when given) and, unless the directory is already
    /// readable by every container, its access entry added.
    /// </summary>
    /// <exception cref="Errors.GrantRefusedException">The directory may no longer be granted; nothing was changed.</exception>
    /// <exception cref="Errors.Ag1Exception"><c>AG1-AUT-015</c>: the directory is no longer the one that was prepared; nothing was changed.</exception>
    ValueTask<ToolchainGrant> ApplyToolchainGrantAsync(ToolchainGrantPlan plan, ControlConsumption? consumption, CancellationToken cancellationToken);

    /// <summary>Revokes a toolchain grant and restores the directory's access control.</summary>
    ValueTask RevokeToolchainAsync(string directory, CancellationToken cancellationToken);

    /// <summary>
    /// Revokes a toolchain grant: its access entry, when it has one, is removed first, then the revoke is journaled on
    /// <paramref name="stream"/> with <paramref name="consumption"/> spent first in the same batch.
    /// </summary>
    ValueTask RevokeToolchainAsync(string directory, WorkspaceId stream, ControlConsumption? consumption, CancellationToken cancellationToken);

    /// <summary>Every active toolchain grant.</summary>
    ValueTask<IReadOnlyList<ToolchainGrant>> ListToolchainsAsync(CancellationToken cancellationToken);
}
