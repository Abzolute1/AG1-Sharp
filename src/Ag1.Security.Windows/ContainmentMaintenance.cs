using Ag1.Domain.Containment;
using Ag1.Security.Windows.Launching;
using Ag1.Security.Windows.Profiles;
using Microsoft.Win32.SafeHandles;
using Windows.Win32;

namespace Ag1.Security.Windows;

/// <summary>Maintenance and inspection entry points used by <c>ag1s-probe</c> and by tests.</summary>
public static class ContainmentMaintenance
{
    /// <summary>The names of every AppContainer profile this product has registered for the current user.</summary>
    public static IReadOnlyList<string> RegisteredProfiles() => AppContainerProfile.RegisteredNames(CapabilityNames.Prefix);

    /// <summary>
    /// Those of <paramref name="names"/> that are registered for the current user, in ordinal order, each looked up by its own SID
    /// as <see cref="DeleteProfiles"/> does: what an uninstall shows it will delete. A listing of every profile can skip one while
    /// other programs create and delete theirs (seen 2026-12-10: the question said 2 profiles and 3 were deleted).
    /// </summary>
    public static IReadOnlyList<string> RegisteredOf(IReadOnlyCollection<string> names)
    {
        ArgumentNullException.ThrowIfNull(names);
        return [.. names.Distinct(StringComparer.Ordinal).Where(AppContainerProfile.Exists).Order(StringComparer.Ordinal)];
    }

    /// <summary>
    /// Deletes those of <paramref name="names"/> that are registered for the current user, and no other profile: an
    /// installation's own, named by its journal (plan revision 130, H9). Returns the names that were deleted.
    /// </summary>
    public static IReadOnlyList<string> DeleteProfiles(IReadOnlyCollection<string> names)
    {
        // Each name is looked up by its own SID, never found in a listing of every profile: other programs create and delete
        // containers all the while, and a listing of a registry key that changes under it can skip a key (seen 2026-12-03: an
        // uninstall deleted two of its three profiles while other tests ran).
        IReadOnlyList<string> registered = RegisteredOf(names);
        foreach (string name in registered)
        {
            AppContainerProfile.Delete(name);
        }

        return registered;
    }

    /// <summary>
    /// Deletes the registered profiles of the containers named by <paramref name="stem"/> (2026-12-03): what the tests' pool does before
    /// a slot is used again, in case its last holder was killed before it revoked. Returns the names that were deleted.
    /// </summary>
    public static IReadOnlyList<string> DeleteContainers(string stem) => DeleteProfiles([.. CapabilityNames.ContainerProfiles(stem)]);

    /// <summary>
    /// Removes the access entries of <paramref name="sids"/> from a directory: what <c>ag1s-probe cleanup</c> does for an
    /// entry a test run registered in its manifest and did not live to remove (design spec P2.9, revision 13).
    /// </summary>
    public static void RemoveAccessEntries(string directory, IReadOnlyCollection<string> sids) =>
        Grants.DirectoryAcl.Remove(directory, [.. sids]);

    /// <summary>
    /// Removes AG1's one deny entry from the user's window station <c>WinSta0</c>, which <see cref="ContainmentOptions.DenyUserStation"/>
    /// adds (audit 2026-12-02, C5), and nothing else; returns whether it was there.
    /// </summary>
    public static bool RemoveUserStationDeny() => UserStationDeny.Remove();

    /// <summary>Whether the user's window station holds AG1's one deny entry.</summary>
    public static bool UserStationDenyPresent() => UserStationDeny.IsPresent();

    /// <summary>The token of the calling process and whether it is in any job, as the launcher would read it.</summary>
    public static TokenFacts ReadOwnToken()
    {
        using SafeFileHandle self = PInvoke.GetCurrentProcess_SafeHandle();
        using var anyJob = new SafeFileHandle(nint.Zero, ownsHandle: false);
        return TokenReader.Read(self, anyJob);
    }
}
