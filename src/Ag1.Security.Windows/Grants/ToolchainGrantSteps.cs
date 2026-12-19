using Ag1.Domain.Authority;
using Ag1.Domain.Containment;
using Ag1.Domain.Errors;
using Ag1.Domain.Ids;
using Ag1.Domain.Ports;
using Ag1.Security.Windows.Launching;
using Ag1.Security.Windows.Profiles;

namespace Ag1.Security.Windows.Grants;

/// <summary>
/// The toolchain half of <see cref="AclWorkspaceGrantStore"/> (design spec P2.4 contract 5; audit 2026-12-02, C4): a
/// directory outside every workspace that containers read and execute, with the traverse entry on the folders above it the
/// user owns (W), journaled with the grant and removed with the last grant that needs it.
/// </summary>
internal sealed class ToolchainGrantSteps
{
    private readonly ContainmentOptions _options;
    private readonly IContainmentJournal _journal;
    private readonly Func<string?, CancellationToken, ValueTask<IReadOnlyList<string>>> _neededFolders;

    /// <summary>Creates the steps.</summary>
    /// <param name="options">The data root and the installation, which no grant may touch.</param>
    /// <param name="journal">Records grants and revokes, and knows the active ones.</param>
    /// <param name="neededFolders">The folders the active grants need a traverse entry on, leaving out the path given.</param>
    public ToolchainGrantSteps(ContainmentOptions options, IContainmentJournal journal, Func<string?, CancellationToken, ValueTask<IReadOnlyList<string>>> neededFolders)
    {
        _options = options;
        _journal = journal;
        _neededFolders = neededFolders;
    }

    /// <summary>Prepares and applies at once, without an approval.</summary>
    public async ValueTask<ToolchainGrant> GrantAsync(WorkspaceId requestedFor, string directory, CancellationToken cancellationToken)
    {
        ToolchainGrantPlan plan = await PrepareAsync(directory, requestedFor, cancellationToken).ConfigureAwait(false);
        return await ApplyAsync(plan, consumption: null, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>Resolves the directory, applies the refusal list, and decides how containers will reach it; changes nothing.</summary>
    public async ValueTask<ToolchainGrantPlan> PrepareAsync(string directory, WorkspaceId stream, CancellationToken cancellationToken)
    {
        GrantTarget target = GrantTarget.Resolve(directory);
        ToolchainAccess access = await ToolchainGrants.RequireGrantableAsync(target, await MachinePlacesAsync(cancellationToken).ConfigureAwait(false)).ConfigureAwait(false);
        ToolchainRole role = ToolchainLayout.RoleOf(target.Path);
        return new ToolchainGrantPlan(stream, target.Path, target.VolumeSerial, target.FileId, access, role, ToolchainLayout.SearchDirectories(target.Path, role));
    }

    /// <summary>Applies a prepared grant: checked again, journaled with its traverse folders, then the entries added.</summary>
    public async ValueTask<ToolchainGrant> ApplyAsync(ToolchainGrantPlan plan, ControlConsumption? consumption, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(plan);
        GrantTarget target = GrantTarget.Resolve(plan.Path);
        if (!string.Equals(target.Path, plan.Path, StringComparison.Ordinal) || target.VolumeSerial != plan.VolumeSerial || target.FileId != plan.FileId)
        {
            throw new Ag1Exception(ErrorCodes.ApprovalStale, $"'{plan.Path}' is no longer the directory that was shown; nothing was granted.");
        }

        ToolchainAccess access = await ToolchainGrants.RequireGrantableAsync(target, await MachinePlacesAsync(cancellationToken).ConfigureAwait(false)).ConfigureAwait(false);
        if (access != plan.Access)
        {
            throw new Ag1Exception(ErrorCodes.ApprovalStale, $"How containers reach '{plan.Path}' is no longer what was shown; nothing was granted.");
        }

        var grant = new ToolchainGrant(plan.RequestedFor, target.Path, CapabilitySids.Derive(CapabilityNames.Toolchain), DirectoryAcl.ReadSddl(target.Path));
        IReadOnlyList<string> folders = TraverseFolders.Above(target.Path, _options.TraverseFloor);
        await _journal.ToolchainGrantedAsync(grant, folders, consumption, cancellationToken).ConfigureAwait(false);
        try
        {
            if (access != ToolchainAccess.AlreadyReadable)
            {
                // A directory every container reads already is recorded and put on the search path, and not changed.
                DirectoryAcl.Grant(grant.Path, (grant.CapabilitySid, DirectoryAcl.ReadAndExecute));
            }

            TraverseFolders.Ensure(folders);
            return grant;
        }
        catch
        {
            await RevokeAsync(grant, grant.RequestedFor, consumption: null, CancellationToken.None).ConfigureAwait(false);
            throw;
        }
    }

    /// <summary>The active grant of <paramref name="directory"/>.</summary>
    public async ValueTask<ToolchainGrant> FindAsync(string directory, CancellationToken cancellationToken)
    {
        string wanted = Path.IsPathFullyQualified(directory) ? Path.TrimEndingDirectorySeparator(Path.GetFullPath(directory)) : directory;
        IReadOnlyList<ToolchainGrant> grants = await _journal.ActiveToolchainGrantsAsync(cancellationToken).ConfigureAwait(false);
        return grants.FirstOrDefault(candidate => string.Equals(candidate.Path, wanted, StringComparison.OrdinalIgnoreCase))
            ?? throw new ContainmentException(ErrorCodes.GrantNotFound, $"'{directory}' has no active toolchain grant.");
    }

    /// <summary>
    /// Removes what the grant added, then journals the revoke: the toolchain capability's entry, unless the directory had one
    /// before the grant (an installer's or an administrator's, or a Program Files directory the grant never changed), and the
    /// traverse entries no other grant needs.
    /// </summary>
    public async ValueTask RevokeAsync(ToolchainGrant grant, WorkspaceId stream, ControlConsumption? consumption, CancellationToken cancellationToken)
    {
        TraverseFolders.Release(TraverseFolders.Above(grant.Path, _options.TraverseFloor), await _neededFolders(grant.Path, cancellationToken).ConfigureAwait(false));
        bool added = !grant.PreGrantSddl.Contains(grant.CapabilitySid, StringComparison.OrdinalIgnoreCase);
        if (added && Directory.Exists(grant.Path) && DirectoryAcl.HasEntry(grant.Path, grant.CapabilitySid))
        {
            DirectoryAcl.Remove(grant.Path, grant.CapabilitySid);
            ObjectAcl.RestoreInheritanceMark(grant.Path, grant.PreGrantSddl);
        }
        await _journal.ToolchainRevokedAsync(grant, stream, consumption, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>The machine's protected places and the roots of every active workspace and toolchain grant.</summary>
    public async ValueTask<GrantEnvironment> MachinePlacesAsync(CancellationToken cancellationToken)
    {
        IReadOnlyList<WorkspaceGrant> workspaces = await _journal.ActiveWorkspaceGrantsAsync(cancellationToken).ConfigureAwait(false);
        IReadOnlyList<ToolchainGrant> toolchains = await _journal.ActiveToolchainGrantsAsync(cancellationToken).ConfigureAwait(false);
        string[] granted = [.. workspaces.Select(static grant => grant.RootPath), .. toolchains.Select(static grant => grant.Path)];
        return GrantEnvironment.ForCurrentUser(_options.DataRoot, _options.Installation, granted);
    }
}
