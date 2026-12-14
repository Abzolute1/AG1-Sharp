using Ag1.Domain.Authority;
using Ag1.Domain.Containment;
using Ag1.Domain.Errors;
using Ag1.Domain.Ids;
using Ag1.Domain.Ports;
using Ag1.Testing.Manifest;

namespace Ag1.Testing.Containment;

/// <summary>
/// A grant store that registers in the test manifest every AppContainer profile a workspace grant may create, before the
/// grant is applied, and records them deleted once the grant is undone or revoked. A test run that is killed in between
/// leaves a manifest that names them, and <c>ag1s-probe cleanup</c> deletes exactly those (audit 2026-12-02, C8). The names come
/// from <paramref name="containers"/>, the same the store under it uses.
/// </summary>
public sealed class ManifestGrantStore(IWorkspaceGrantStore inner, IContainerNames containers) : IWorkspaceGrantStore
{
    /// <inheritdoc />
    public ValueTask<GrantPlan> PrepareGrantAsync(string directory, CancellationToken cancellationToken) =>
        inner.PrepareGrantAsync(directory, cancellationToken);

    /// <inheritdoc />
    public ValueTask<WorkspaceGrant> ApplyGrantAsync(GrantPlan plan, ControlConsumption? consumption, CancellationToken cancellationToken) =>
        ApplyGrantAsync(plan, consumption, progress: null, cancellationToken);

    /// <inheritdoc />
    public async ValueTask<WorkspaceGrant> ApplyGrantAsync(GrantPlan plan, ControlConsumption? consumption, IProgress<GrantProgress>? progress, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(plan);
        IReadOnlyList<string> profiles = CapabilityNames.OwnedProfiles(plan.WorkspaceId, await containers.StemOfAsync(plan.WorkspaceId, plan.VolumeSerial, plan.FileId, cancellationToken).ConfigureAwait(false));
        TestManifest.CreatingProfiles(profiles);
        try
        {
            return await inner.ApplyGrantAsync(plan, consumption, progress, cancellationToken).ConfigureAwait(false);
        }
        catch
        {
            // A grant that failed was undone completely, its profiles with it.
            TestManifest.DeletedProfiles(profiles);
            throw;
        }
    }

    /// <inheritdoc />
    public async ValueTask RevokeAsync(WorkspaceId workspaceId, CancellationToken cancellationToken)
    {
        WorkspaceGrant grant = await inner.FindAsync(workspaceId, cancellationToken).ConfigureAwait(false)
            ?? throw new ContainmentException(ErrorCodes.GrantNotFound, $"Workspace {workspaceId} has no active grant.");
        await inner.RevokeAsync(workspaceId, cancellationToken).ConfigureAwait(false);
        TestManifest.DeletedProfiles(CapabilityNames.OwnedProfiles(workspaceId, await containers.StemOfAsync(grant, cancellationToken).ConfigureAwait(false)));
    }

    /// <inheritdoc />
    public ValueTask<WorkspaceGrant?> FindAsync(WorkspaceId workspaceId, CancellationToken cancellationToken) => inner.FindAsync(workspaceId, cancellationToken);

    /// <inheritdoc />
    public ValueTask<IReadOnlyList<WorkspaceGrant>> ListAsync(CancellationToken cancellationToken) => inner.ListAsync(cancellationToken);

    /// <inheritdoc />
    public ValueTask<ToolchainGrant> GrantToolchainAsync(WorkspaceId requestedFor, string directory, CancellationToken cancellationToken) =>
        inner.GrantToolchainAsync(requestedFor, directory, cancellationToken);

    /// <inheritdoc />
    public ValueTask<ToolchainGrantPlan> PrepareToolchainGrantAsync(string directory, CancellationToken cancellationToken) =>
        inner.PrepareToolchainGrantAsync(directory, cancellationToken);

    /// <inheritdoc />
    public ValueTask<ToolchainGrant> ApplyToolchainGrantAsync(ToolchainGrantPlan plan, ControlConsumption? consumption, CancellationToken cancellationToken) =>
        inner.ApplyToolchainGrantAsync(plan, consumption, cancellationToken);

    /// <inheritdoc />
    public ValueTask RevokeToolchainAsync(string directory, CancellationToken cancellationToken) => inner.RevokeToolchainAsync(directory, cancellationToken);

    /// <inheritdoc />
    public ValueTask RevokeToolchainAsync(string directory, WorkspaceId stream, ControlConsumption? consumption, CancellationToken cancellationToken) =>
        inner.RevokeToolchainAsync(directory, stream, consumption, cancellationToken);

    /// <inheritdoc />
    public ValueTask<IReadOnlyList<ToolchainGrant>> ListToolchainsAsync(CancellationToken cancellationToken) => inner.ListToolchainsAsync(cancellationToken);
}
