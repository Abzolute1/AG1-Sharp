using Ag1.Domain.Containment;
using Ag1.Security.Windows.Paths;

namespace Ag1.Security.Windows.Grants;

/// <summary>
/// Which directories may be granted (design spec P2.4 contract 3 step 2 and contract 5). The rules compare final paths by
/// ancestry, component by component: the target's as the file system reported it, and every protected place both as named
/// and as resolved, so that a place reached through a junction is still recognised (audit 2026-12-02, C9). They only refuse,
/// and they are checked before anything is changed.
/// </summary>
internal static class GrantRules
{
    /// <summary>
    /// The first reason the place of <paramref name="target"/> rules it out as a workspace, or <see cref="GrantRefusal.None"/>.
    /// Its size is a separate question (<see cref="CheckSize"/>), asked last because answering it walks the tree.
    /// </summary>
    public static GrantRefusal Check(GrantTarget target, GrantEnvironment environment) => Check(target, environment, toolchain: false).Refusal;

    /// <summary>
    /// The first reason the place of <paramref name="target"/> rules it out as a toolchain, or <see cref="GrantRefusal.None"/>,
    /// and whether it lies inside Program Files (audit 2026-12-02, T1): there a toolchain is read in place through the access
    /// every container already has, which the caller must find, since nothing is ever written there. The Program Files
    /// directories themselves, anything containing them, their Store apps, Windows and ProgramData stay refused. A toolchain
    /// is shared by every workspace, so one that is or contains a credential file is refused as well.
    /// </summary>
    public static (GrantRefusal Refusal, bool InProgramFiles) CheckToolchain(GrantTarget target, GrantEnvironment environment) =>
        Check(target, environment, toolchain: true);

    /// <summary>The credential file of <paramref name="environment"/> that <paramref name="path"/> is or contains, or null.</summary>
    public static string? CredentialFileWithin(string path, GrantEnvironment environment) =>
        environment.CredentialFiles.FirstOrDefault(file => IsOrIsInside(file, path));

    /// <summary>Whether a tree of <paramref name="entryCount"/> files and directories is too large to grant.</summary>
    public static GrantRefusal CheckSize(long entryCount) =>
        entryCount > GrantTarget.MaxEntries ? GrantRefusal.TooLarge : GrantRefusal.None;

    /// <summary>Whether one directory is the other or lies inside it, compared component by component without regard to case.</summary>
    public static bool IsOrIsInside(string path, string ancestor)
    {
        string trimmed = ancestor.TrimEnd('\\');
        return string.Equals(path.TrimEnd('\\'), trimmed, StringComparison.OrdinalIgnoreCase)
            || path.StartsWith(trimmed + @"\", StringComparison.OrdinalIgnoreCase);
    }

    private static (GrantRefusal Refusal, bool InProgramFiles) Check(GrantTarget target, GrantEnvironment environment, bool toolchain)
    {
        string path = target.Path;
        if (AbsolutePath.IsDriveRoot(path))
        {
            return (GrantRefusal.VolumeRoot, false);
        }

        if (!string.Equals(target.FileSystem, "NTFS", StringComparison.OrdinalIgnoreCase))
        {
            return (GrantRefusal.NotNtfs, false);
        }

        if (environment.UserProfile.Any(profile => IsOrContains(path, profile)))
        {
            return (GrantRefusal.UserProfile, false);
        }

        bool inProgramFiles = toolchain && environment.ProgramFiles.Any(root => IsOrIsInside(path, root) && !IsOrContains(path, root));
        bool closed = inProgramFiles
            ? environment.ClosedToToolchains.Any(system => Overlaps(path, system)) || environment.NeverToolchains.Any(never => Overlaps(path, never))
            : environment.SystemDirectories.Any(system => Overlaps(path, system));
        if (closed)
        {
            return (GrantRefusal.SystemDirectory, false);
        }

        if (Overlaps(path, environment.DataRoot))
        {
            return (GrantRefusal.DataRoot, false);
        }

        if (Overlaps(path, environment.Installation))
        {
            return (GrantRefusal.Installation, false);
        }

        if (environment.CredentialDirectories.Any(credentials => Overlaps(path, credentials))
            || (toolchain && CredentialFileWithin(path, environment) is not null))
        {
            return (GrantRefusal.HoldsCredentials, false);
        }

        return environment.GrantedRoots.Any(granted => Overlaps(path, granted))
            ? (GrantRefusal.OverlapsExistingGrant, false)
            : (GrantRefusal.None, inProgramFiles);
    }

    /// <summary>Whether one directory is the other, is inside it, or contains it.</summary>
    private static bool Overlaps(string path, string other) => IsOrIsInside(path, other) || IsOrContains(path, other);

    private static bool IsOrContains(string path, string descendant) => IsOrIsInside(descendant, path);
}
