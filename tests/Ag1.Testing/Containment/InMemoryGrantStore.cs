using System.Globalization;
using Ag1.Domain.Authority;
using Ag1.Domain.Containment;
using Ag1.Domain.Errors;
using Ag1.Domain.Ids;
using Ag1.Domain.Ports;

namespace Ag1.Testing.Containment;

/// <summary>
/// The deterministic stand-in for the workspace grant store (design spec §5.4): it touches no directory and
/// no access control list, and keeps the same promises about what may be granted that do not need the file
/// system to check - a directory is granted at most once, nothing inside or around a grant is granted, and only
/// what was granted can be revoked.
/// </summary>
public sealed class InMemoryGrantStore : IWorkspaceGrantStore
{
    private const string Sddl = "D:";

    private readonly IIdSource _ids;
    private readonly List<WorkspaceGrant> _workspaces = [];
    private readonly List<ToolchainGrant> _toolchains = [];

    public InMemoryGrantStore(IIdSource ids) => _ids = ids;

    /// <inheritdoc />
    public ValueTask<GrantPlan> PrepareGrantAsync(string directory, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        string path = Normalize(directory);
        RequireFree(path);
        WorkspaceId id = WorkspaceId.New(_ids);
        return ValueTask.FromResult(new GrantPlan(id, path, VolumeSerial: 1, FileId: id.Value));
    }

    /// <inheritdoc />
    public ValueTask<WorkspaceGrant> ApplyGrantAsync(GrantPlan plan, ControlConsumption? consumption, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        RequireFree(plan.RootPath);
        WorkspaceId id = plan.WorkspaceId;
        var grant = new WorkspaceGrant(
            id,
            plan.RootPath,
            plan.VolumeSerial,
            plan.FileId,
            ReadSid: Sid(_workspaces.Count, 1),
            WriteSid: Sid(_workspaces.Count, 2),
            CapabilityNames.Profile(id),
            Sddl);
        _workspaces.Add(grant);
        return ValueTask.FromResult(grant);
    }

    /// <inheritdoc />
    public ValueTask RevokeAsync(WorkspaceId workspaceId, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (_workspaces.RemoveAll(grant => grant.WorkspaceId == workspaceId) == 0)
        {
            throw new ContainmentException(ErrorCodes.GrantNotFound, $"Workspace {workspaceId} has no active grant.");
        }

        return ValueTask.CompletedTask;
    }

    /// <inheritdoc />
    public ValueTask<WorkspaceGrant?> FindAsync(WorkspaceId workspaceId, CancellationToken cancellationToken) =>
        ValueTask.FromResult(_workspaces.Find(grant => grant.WorkspaceId == workspaceId));

    /// <inheritdoc />
    public ValueTask<IReadOnlyList<WorkspaceGrant>> ListAsync(CancellationToken cancellationToken) =>
        ValueTask.FromResult<IReadOnlyList<WorkspaceGrant>>([.. _workspaces]);

    /// <inheritdoc />
    public ValueTask<ToolchainGrant> GrantToolchainAsync(WorkspaceId requestedFor, string directory, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        string path = Normalize(directory);
        RequireFree(path);
        var grant = new ToolchainGrant(requestedFor, path, "S-1-15-3-1024-9", Sddl);
        _toolchains.Add(grant);
        return ValueTask.FromResult(grant);
    }

    /// <inheritdoc />
    public ValueTask<ToolchainGrantPlan> PrepareToolchainGrantAsync(string directory, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        string path = Normalize(directory);
        RequireFree(path);
        WorkspaceId stream = WorkspaceId.New(_ids);
        return ValueTask.FromResult(new ToolchainGrantPlan(stream, path, VolumeSerial: 1, FileId: stream.Value, ToolchainAccess.AccessEntry, ToolchainRole.Programs, [path]));
    }

    /// <inheritdoc />
    public ValueTask<ToolchainGrant> ApplyToolchainGrantAsync(ToolchainGrantPlan plan, ControlConsumption? consumption, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(plan);
        return GrantToolchainAsync(plan.RequestedFor, plan.Path, cancellationToken);
    }

    /// <inheritdoc />
    public ValueTask RevokeToolchainAsync(string directory, WorkspaceId stream, ControlConsumption? consumption, CancellationToken cancellationToken) =>
        RevokeToolchainAsync(directory, cancellationToken);

    /// <inheritdoc />
    public ValueTask RevokeToolchainAsync(string directory, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        string path = Normalize(directory);
        if (_toolchains.RemoveAll(grant => string.Equals(grant.Path, path, StringComparison.OrdinalIgnoreCase)) == 0)
        {
            throw new ContainmentException(ErrorCodes.GrantNotFound, $"'{directory}' has no active toolchain grant.");
        }

        return ValueTask.CompletedTask;
    }

    /// <inheritdoc />
    public ValueTask<IReadOnlyList<ToolchainGrant>> ListToolchainsAsync(CancellationToken cancellationToken) =>
        ValueTask.FromResult<IReadOnlyList<ToolchainGrant>>([.. _toolchains]);

    private void RequireFree(string path)
    {
        if (_workspaces.Select(static grant => grant.RootPath).Concat(_toolchains.Select(static grant => grant.Path)).Any(granted => Overlap(path, granted)))
        {
            throw new GrantRefusedException(GrantRefusal.OverlapsExistingGrant, $"'{path}' is inside or around a directory that is already granted.");
        }
    }

    private static bool Overlap(string one, string other) =>
        string.Equals(one, other, StringComparison.OrdinalIgnoreCase)
        || one.StartsWith(other + @"\", StringComparison.OrdinalIgnoreCase)
        || other.StartsWith(one + @"\", StringComparison.OrdinalIgnoreCase);

    private static string Normalize(string directory)
    {
        if (!Path.IsPathFullyQualified(directory))
        {
            throw new GrantRefusedException(GrantRefusal.NotADirectory, $"'{directory}' is not a full path.");
        }

        return Path.TrimEndingDirectorySeparator(Path.GetFullPath(directory));
    }

    private static string Sid(int workspace, int kind) =>
        string.Create(CultureInfo.InvariantCulture, $"S-1-15-3-1024-{workspace + 1}-{kind}");
}
