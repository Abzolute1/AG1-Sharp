using Ag1.Domain.Ids;

namespace Ag1.Domain.Containment;

/// <summary>
/// Which AppContainers a workspace grant's processes run in: the stem of its four container profiles
/// (<see cref="CapabilityNames.ContainerProfiles"/>). Windows keeps one entry in a table of the sign-in for every distinct
/// container that ever started a process and frees none of them before the user signs out (measured 2026-12-03, see
/// <c>AppContainerTable</c>), so the stems a product hands out are what it consumes of that table. The installed Host uses
/// <see cref="FolderContainers"/>; the tests lease theirs from a small fixed pool, so that no test run starts a container
/// that was never started before.
/// </summary>
public interface IContainerNames
{
    /// <summary>
    /// The stem of the containers of the workspace <paramref name="workspaceId"/>, whose root has the identity
    /// <paramref name="volumeSerial"/> and <paramref name="fileId"/>. The same for every call about one workspace, after its revoke
    /// too (an uninstall deletes the profiles of every workspace the journal ever granted); no two grants in force at once may have
    /// the same stem, which the grant store checks. It may wait (a test's pool waits for a free slot), never for long.
    /// </summary>
    ValueTask<string> StemOfAsync(WorkspaceId workspaceId, ulong volumeSerial, UInt128 fileId, CancellationToken cancellationToken);

    /// <summary>The stem of a grant's containers (<see cref="StemOfAsync(WorkspaceId, ulong, UInt128, CancellationToken)"/>).</summary>
    ValueTask<string> StemOfAsync(WorkspaceGrant grant, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(grant);
        return StemOfAsync(grant.WorkspaceId, grant.VolumeSerial, grant.FileId, cancellationToken);
    }
}
