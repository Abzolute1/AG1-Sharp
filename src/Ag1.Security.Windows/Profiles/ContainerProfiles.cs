using Ag1.Domain.Containment;
using Ag1.Domain.Errors;

namespace Ag1.Security.Windows.Profiles;

/// <summary>
/// The AppContainer profiles of a granted workspace (audit 2026-12-02, C1): one for each tier and one for the write tier's
/// verifiers, named by <see cref="CapabilityNames.ContainerProfile"/> from the stem <see cref="IContainerNames"/> gives the grant.
/// Windows gives a contained process's own container full access to it and no other container any, so a process of one
/// container cannot open, and run code in, a process of another. A grant creates them, a revoke deletes them, and every launch
/// makes sure its own exists: the SID derives from the name alone, so a profile created again is the same container. Profiles
/// left from before (the single profile of before audit 2026-12-02, and those named by the workspace's id until 2026-12-03)
/// run nothing any more, and the first launch after the change deletes them.
/// </summary>
internal static class ContainerProfiles
{
    /// <summary>Creates every container profile of the grant that does not exist yet.</summary>
    public static void EnsureAll(string stem)
    {
        foreach (string name in CapabilityNames.ContainerProfiles(stem))
        {
            AppContainerProfile.Ensure(name);
        }
    }

    /// <summary>
    /// The profile a launch runs in, created when it does not exist, and the profiles of before deleted when they are still there.
    /// Returns the profile's name and its container SID.
    /// </summary>
    public static (string Name, string Sid) EnsureFor(WorkspaceGrant grant, string stem, ContainmentTier tier, ContainerRole role)
    {
        string name = CapabilityNames.ContainerProfile(stem, tier, role);
        string sid = AppContainerProfile.Exists(name) ? AppContainerProfile.SidOf(name) : AppContainerProfile.Ensure(name);
        DeleteEarlierProfiles(grant);
        return (name, sid);
    }

    /// <summary>Deletes every profile the grant may have registered, those of before included.</summary>
    public static void DeleteAll(WorkspaceGrant grant, string stem)
    {
        foreach (string name in CapabilityNames.OwnedProfiles(grant.WorkspaceId, stem).Append(grant.ProfileName).Distinct(StringComparer.Ordinal))
        {
            AppContainerProfile.Delete(name);
        }
    }

    /// <summary>
    /// The upgrade of a grant made before its containers were named by its folder. Its earlier profiles only take space: no launch
    /// uses them, and their SIDs are on no access list (every grant's entries are for capability SIDs). Should one not go now, a
    /// later launch tries again and a revoke deletes it, so the launch goes on.
    /// </summary>
    private static void DeleteEarlierProfiles(WorkspaceGrant grant)
    {
        foreach (string name in CapabilityNames.LegacyContainerProfiles(grant.WorkspaceId).Append(grant.ProfileName).Distinct(StringComparer.Ordinal))
        {
            try
            {
                AppContainerProfile.Delete(name);
            }
            catch (ContainmentException)
            {
                // Left for the next launch or the revoke, as above.
            }
        }
    }
}
