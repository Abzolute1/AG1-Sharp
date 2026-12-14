namespace Ag1.Desktop.Presentation.Shell;

/// <summary>
/// Folder paths as the composer's folder chooser compares them (plan revision 150): full, with backslashes, without a trailing separator
/// (a drive keeps its own), compared component by component without regard to case, as the Host's grant rules compare them; and the
/// final form of a path, with short (8.3) names spelled out and junctions and links followed, so that a protected place reached another
/// way is still recognised.
/// </summary>
public static class FolderPaths
{
    /// <summary><paramref name="path"/> made full, with backslashes and no trailing separator; a drive root keeps its <c>\</c>.</summary>
    public static string Normal(string path)
    {
        ArgumentNullException.ThrowIfNull(path);
        return Path.TrimEndingDirectorySeparator(Path.GetFullPath(path.Trim().Replace('/', '\\')));
    }

    /// <summary>Whether two paths name the same folder, without regard to case or a trailing separator.</summary>
    public static bool Same(string one, string other) =>
        string.Equals(Trimmed(one), Trimmed(other), StringComparison.OrdinalIgnoreCase);

    /// <summary>Whether <paramref name="path"/> is <paramref name="ancestor"/> or lies inside it, component by component.</summary>
    public static bool IsOrIsInside(string path, string ancestor)
    {
        string inner = Trimmed(path);
        string outer = Trimmed(ancestor);
        return outer.Length > 0
            && (string.Equals(inner, outer, StringComparison.OrdinalIgnoreCase) || inner.StartsWith(outer + @"\", StringComparison.OrdinalIgnoreCase));
    }

    /// <summary>Whether one path is the other, lies inside it, or holds it.</summary>
    public static bool Overlaps(string one, string other) => IsOrIsInside(one, other) || IsOrIsInside(other, one);

    /// <summary>Whether <paramref name="path"/> is the root of a drive, such as <c>C:\</c>.</summary>
    public static bool IsDriveRoot(string path)
    {
        string normal = Trimmed(path);
        return normal.Length == 2 && char.IsAsciiLetter(normal[0]) && normal[1] == ':';
    }

    /// <summary>
    /// The forms <paramref name="path"/> is known by: as named, and its final form when that differs. Reads the file system; a path that
    /// cannot be read is known only as named.
    /// </summary>
    public static IReadOnlyList<string> Forms(string path)
    {
        if (string.IsNullOrWhiteSpace(path) || !Path.IsPathFullyQualified(path))
        {
            return [];
        }

        string named = Normal(path);
        string final = Final(named);
        return Same(final, named) ? [named] : [named, final];
    }

    /// <summary>
    /// <paramref name="path"/> with every short (8.3) name spelled out and every junction or link on the way followed to where it leads; the
    /// path as given where a part does not exist or cannot be read.
    /// </summary>
    public static string Final(string path)
    {
        string named = Normal(path);
        string root = Path.GetPathRoot(named) ?? string.Empty;
        if (root.Length == 0 || root.StartsWith(@"\\", StringComparison.Ordinal))
        {
            return named;
        }

        try
        {
            string current = root;
            foreach (string part in named[root.Length..].Split('\\', StringSplitOptions.RemoveEmptyEntries))
            {
                string next = Path.Combine(current, part);
                if (part.Contains('~', StringComparison.Ordinal) && new DirectoryInfo(current).EnumerateDirectories(part).FirstOrDefault() is { } spelled)
                {
                    // Windows matches a search pattern against short names too, and answers with the long one.
                    next = spelled.FullName;
                }

                var folder = new DirectoryInfo(next);
                if (folder.Exists && folder.LinkTarget is not null && folder.ResolveLinkTarget(returnFinalTarget: true) is { } target)
                {
                    next = Normal(target.FullName);
                }

                current = next;
            }

            return Normal(current);
        }
        catch (Exception unreadable) when (unreadable is IOException or UnauthorizedAccessException or ArgumentException or System.Security.SecurityException)
        {
            return named;
        }
    }

    private static string Trimmed(string path) => (path ?? string.Empty).Trim().Replace('/', '\\').TrimEnd('\\');
}
