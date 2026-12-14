using System.Security.AccessControl;
using Ag1.Domain.Containment;
using Ag1.Security.Windows.Profiles;

namespace Ag1.Security.Windows.Grants;

/// <summary>
/// The traverse entries on the folders above what containers are given (audit 2026-12-02, W): a container cannot read the
/// attributes of a folder it has no entry on, so Node cannot resolve a script's real path, <c>git init</c> fails and
/// <c>cmd</c> cannot change into the workspace. Every folder above a workspace, a toolchain or the data root whose access
/// list the user may change (the profile folder and everything the user made below it) gets one non-inheriting entry for
/// <see cref="CapabilityNames.Traverse"/>: read attributes, traverse, synchronize. It lists nothing and reads no file, and it
/// is set on the folder alone, so no file below is touched. The volume root and the profiles folder, which only an
/// administrator may change, stay closed. Which folders need an entry is a function of the active grants, so an entry is
/// removed when the last grant that needs it goes, and the Host puts back what a crash left out at its start.
/// </summary>
internal static class TraverseFolders
{
    /// <summary>What the entry allows: the attributes of the folder, and passing through it.</summary>
    public const FileSystemRights Rights = FileSystemRights.ReadAttributes | FileSystemRights.Traverse | FileSystemRights.Synchronize;

    private static readonly Lazy<string> SidOf = new(static () => CapabilitySids.Derive(CapabilityNames.Traverse));

    /// <summary>The traverse capability's SID.</summary>
    public static string Sid => SidOf.Value;

    /// <summary>
    /// The folders above <paramref name="path"/> (never the path itself) whose access list the current user may change, from
    /// the top down; with a <paramref name="floor"/>, only that folder and those below it.
    /// </summary>
    public static IReadOnlyList<string> Above(string path, string? floor)
    {
        var folders = new List<string>();
        for (string? folder = Path.GetDirectoryName(Path.TrimEndingDirectorySeparator(path)); folder is not null; folder = Path.GetDirectoryName(folder))
        {
            if (floor is not null && !GrantRules.IsOrIsInside(folder, floor))
            {
                break;
            }

            if (Directory.Exists(folder) && ObjectAcl.MayChange(folder))
            {
                folders.Add(folder);
            }
        }

        folders.Reverse();
        return folders;
    }

    /// <summary>The folders every path of <paramref name="paths"/> needs an entry on, without repeats, in path order.</summary>
    public static IReadOnlyList<string> Needed(IEnumerable<string> paths, string? floor) =>
        [.. paths.SelectMany(path => Above(path, floor)).Distinct(StringComparer.OrdinalIgnoreCase).Order(StringComparer.OrdinalIgnoreCase)];

    /// <summary>Puts the entry on each folder that lacks it; returns the folders that now hold it.</summary>
    public static IReadOnlyList<string> Ensure(IReadOnlyList<string> folders)
    {
        foreach (string folder in folders)
        {
            if (!ObjectAcl.HasExplicit(folder, Sid, AccessControlType.Allow))
            {
                ObjectAcl.Add(folder, Sid, Rights, AccessControlType.Allow);
            }
        }

        return folders;
    }

    /// <summary>
    /// Removes the entry from each of <paramref name="candidates"/> that <paramref name="stillNeeded"/> does not name and that
    /// still exists; returns the folders it was removed from.
    /// </summary>
    public static IReadOnlyList<string> Release(IEnumerable<string> candidates, IReadOnlyCollection<string> stillNeeded)
    {
        var keep = new HashSet<string>(stillNeeded, StringComparer.OrdinalIgnoreCase);
        var released = new List<string>();
        foreach (string folder in candidates.Distinct(StringComparer.OrdinalIgnoreCase))
        {
            if (!keep.Contains(folder) && Directory.Exists(folder) && ObjectAcl.HasExplicit(folder, Sid, AccessControlType.Allow))
            {
                ObjectAcl.Remove(folder, Sid, AccessControlType.Allow);
                released.Add(folder);
            }
        }

        return released;
    }
}
