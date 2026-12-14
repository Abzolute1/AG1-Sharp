namespace Ag1.Domain.Tools;

/// <summary>
/// A glob over workspace paths (P4.4 contract 9's manifest; plan revision 39, V5): segments between <c>/</c>, where
/// <c>**</c> alone stands for any number of whole directories, none included, and a trailing <c>/**</c> for everything
/// inside, at least one more segment; <c>*</c> for any run of characters other than <c>/</c>; every other character for
/// itself; names compared without case, the file system's own rule.
/// </summary>
public sealed class PathGlob
{
    /// <summary>The most globs one manifest takes, and their longest.</summary>
    public const int MaxGlobs = 64, MaxUnits = 260;

    private const string AnyDirectories = "**";

    private readonly string[] _segments;

    private PathGlob(string text, string[] segments)
    {
        Text = text;
        _segments = segments;
    }

    public string Text { get; }

    /// <summary>The glob <paramref name="text"/> means, or why it is refused.</summary>
    public static bool TryParse(string text, out PathGlob? glob, out string? problem)
    {
        glob = null;
        string[] segments = text.Split('/');
        problem = text.Length is 0 or > MaxUnits ? $"a glob is 1 to {MaxUnits} characters"
            : segments.Any(static segment => segment.Length == 0) ? "a glob has no empty segment and no leading or trailing /"
            : segments.Any(static segment => segment.Contains(AnyDirectories, StringComparison.Ordinal) && segment.Length != AnyDirectories.Length) ? "** stands alone between slashes"
            : segments.All(static segment => string.Equals(segment, AnyDirectories, StringComparison.Ordinal)) ? "a glob names more than **"
            : null;
        if (problem is null)
        {
            glob = new PathGlob(text, segments);
        }

        return problem is null;
    }

    /// <summary>Whether the workspace path <paramref name="path"/> (with <c>/</c> between its components) matches.</summary>
    public bool Matches(string path) => Match(_segments, 0, path.Split('/'), 0);

    /// <summary>Whether <paramref name="name"/> matches <paramref name="pattern"/>, where <c>*</c> stands for any run of characters.</summary>
    public static bool Wildcard(string pattern, string name)
    {
        int p = 0, n = 0, star = -1, resume = 0;
        while (n < name.Length)
        {
            if (p < pattern.Length && pattern[p] == '*')
            {
                star = p++;
                resume = n;
            }
            else if (p < pattern.Length && char.ToUpperInvariant(pattern[p]) == char.ToUpperInvariant(name[n]))
            {
                p++;
                n++;
            }
            else if (star >= 0)
            {
                p = star + 1;
                n = ++resume;
            }
            else
            {
                return false;
            }
        }

        while (p < pattern.Length && pattern[p] == '*')
        {
            p++;
        }

        return p == pattern.Length;
    }

    private static bool Match(string[] glob, int g, string[] path, int s)
    {
        if (g == glob.Length)
        {
            return s == path.Length;
        }

        if (string.Equals(glob[g], AnyDirectories, StringComparison.Ordinal))
        {
            // ** takes no segment, or one more, until the rest matches; a last ** takes at least one: what is inside.
            for (int skip = g == glob.Length - 1 ? s + 1 : s; skip <= path.Length; skip++)
            {
                if (Match(glob, g + 1, path, skip))
                {
                    return true;
                }
            }

            return false;
        }

        return s < path.Length && Wildcard(glob[g], path[s]) && Match(glob, g + 1, path, s + 1);
    }
}
