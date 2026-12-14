using Ag1.Domain.Containment;

namespace Ag1.Domain.Ports;

/// <summary>What every <see cref="IWorkspaceGrantStore"/> can do from its two grant steps.</summary>
public static class WorkspaceGrantStoreExtensions
{
    /// <summary>
    /// Grants <paramref name="directory"/> as a new workspace in one call, for a caller that holds the owner's
    /// approval by other means than the Host's question (a test that sets up its workspace). The Host's own
    /// requests always ask, through <see cref="IWorkspaceGrantStore.PrepareGrantAsync"/> and
    /// <see cref="IWorkspaceGrantStore.ApplyGrantAsync(Containment.GrantPlan, Authority.ControlConsumption?, CancellationToken)"/>.
    /// </summary>
    /// <exception cref="Errors.GrantRefusedException">The directory may not be granted; nothing was changed.</exception>
    /// <exception cref="Errors.ContainmentException">The grant could not be applied or verified; it was rolled back.</exception>
    public static async ValueTask<WorkspaceGrant> GrantAsync(this IWorkspaceGrantStore store, string directory, CancellationToken cancellationToken) =>
        await store.ApplyGrantAsync(await store.PrepareGrantAsync(directory, cancellationToken).ConfigureAwait(false), consumption: null, cancellationToken).ConfigureAwait(false);
}
