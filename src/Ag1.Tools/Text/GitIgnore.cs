namespace Ag1.Tools.Text;

/// <summary>
/// The patterns of one <c>.gitignore</c> file, which <c>grep</c> and <c>find</c> honour (audit T6). The supported part of
/// git's rules: blank lines and <c>#</c> comments are skipped, <c>\#</c> and <c>\!</c> stand for the characters, trailing
/// spaces are dropped unless escaped; <c>!</c> re-includes what an earlier pattern left out; a trailing <c>/</c> matches
/// directories only; a pattern with a <c>/</c> at its start or in its middle is anchored to the file's directory, and one
/// without matches a name at any depth below it; <c>*</c>, <c>?</c>, <c>[a-z]</c>, <c>[!a-z]</c> and <c>**</c> (leading,
/// trailing and between slashes) work as in git. Letter case is ignored, as git ignores it on Windows. Not read:
/// <c>.git/info/exclude</c> and a global excludes file; and a file git tracks is not told apart from one it does not.
/// </summary>
public sealed class GitIgnore
{
    /// <summary>The name of the file.</summary>
    public const string FileName = ".gitignore";

    /// <summary>The most patterns one file contributes; the rest of a longer file is not used.</summary>
    public const int MaxPatterns = 2_000;

    private const int MaxPatternLength = 1_024;

    private readonly string _directory;
    private readonly Pattern[] _patterns;

    private GitIgnore(string directory, Pattern[] patterns)
    {
        _directory = directory;
        _patterns = patterns;
    }

    /// <summary>
    /// The patterns of the file in <paramref name="directory"/> (a path below the workspace root with <c>/</c> between
    /// components; empty for the root) whose text is <paramref name="text"/>.
    /// </summary>
    public static GitIgnore Parse(string directory, string text)
    {
        ArgumentNullException.ThrowIfNull(directory);
        ArgumentNullException.ThrowIfNull(text);
        var patterns = new List<Pattern>();
        foreach (string raw in text.Split('\n'))
        {
            if (patterns.Count == MaxPatterns)
            {
                break;
            }

            if (Pattern.TryParse(raw.TrimEnd('\r'), out Pattern? pattern))
            {
                patterns.Add(pattern);
            }
        }

        return new GitIgnore(directory, [.. patterns]);
    }

    /// <summary>
    /// What the file says about the entry at <paramref name="path"/> (below the workspace root, <c>/</c> between
    /// components): true when it is left out, false when a <c>!</c> pattern takes it back, null when no pattern speaks
    /// of it. The last pattern that matches decides.
    /// </summary>
    public bool? Decide(string path, bool isDirectory)
    {
        ArgumentNullException.ThrowIfNull(path);
        string relative;
        if (_directory.Length == 0)
        {
            relative = path;
        }
        else if (path.Length > _directory.Length && path[_directory.Length] == '/' && path.StartsWith(_directory, StringComparison.OrdinalIgnoreCase))
        {
            relative = path[(_directory.Length + 1)..];
        }
        else
        {
            return null;
        }

        string[] components = relative.Split('/');
        for (int index = _patterns.Length - 1; index >= 0; index--)
        {
            if (_patterns[index].IsMatch(components, isDirectory))
            {
                return !_patterns[index].Negated;
            }
        }

        return null;
    }

    /// <summary>Whether a path is left out by the files that apply to it, given deepest first: the deepest file that speaks decides.</summary>
    public static bool Ignores(IEnumerable<GitIgnore> deepestFirst, string path, bool isDirectory)
    {
        ArgumentNullException.ThrowIfNull(deepestFirst);
        foreach (GitIgnore file in deepestFirst)
        {
            if (file.Decide(path, isDirectory) is { } decided)
            {
                return decided;
            }
        }

        return false;
    }

    private sealed class Pattern
    {
        private readonly string[] _segments;
        private readonly bool _directoryOnly;

        private Pattern(string[] segments, bool negated, bool directoryOnly)
        {
            _segments = segments;
            Negated = negated;
            _directoryOnly = directoryOnly;
        }

        public bool Negated { get; }

        public static bool TryParse(string line, [System.Diagnostics.CodeAnalysis.NotNullWhen(true)] out Pattern? pattern)
        {
            pattern = null;
            string text = TrimTrailingSpaces(line);
            if (text.Length == 0 || text.Length > MaxPatternLength || text[0] == '#')
            {
                return false;
            }

            bool negated = text[0] == '!';
            if (negated)
            {
                text = text[1..];
            }
            else if (text.StartsWith("\\#", StringComparison.Ordinal) || text.StartsWith("\\!", StringComparison.Ordinal))
            {
                text = text[1..];
            }

            bool directoryOnly = text.EndsWith('/');
            text = text.TrimEnd('/');
            if (text.Length == 0)
            {
                return false;
            }

            // A slash at the start or in the middle anchors the pattern to the file's directory; without one it is a name at any depth.
            bool anchored = text.Contains('/', StringComparison.Ordinal);
            text = text.TrimStart('/');
            if (text.Length == 0)
            {
                return false;
            }

            string[] segments = text.Split('/');
            pattern = new Pattern(anchored ? segments : ["**", .. segments], negated, directoryOnly);
            return true;
        }

        public bool IsMatch(string[] path, bool isDirectory) =>
            (!_directoryOnly || isDirectory) && Match(path, 0, 0);

        private static string TrimTrailingSpaces(string line)
        {
            int end = line.Length;
            while (end > 0 && line[end - 1] == ' ' && !(end > 1 && line[end - 2] == '\\'))
            {
                end--;
            }

            return line[..end];
        }

        private bool Match(string[] path, int segment, int component)
        {
            if (segment == _segments.Length)
            {
                return component == path.Length;
            }

            if (string.Equals(_segments[segment], "**", StringComparison.Ordinal))
            {
                // A trailing ** is everything inside, never the directory itself.
                int least = segment == _segments.Length - 1 ? component + 1 : component;
                for (int skip = least; skip <= path.Length; skip++)
                {
                    if (Match(path, segment + 1, skip))
                    {
                        return true;
                    }
                }

                return false;
            }

            return component < path.Length && WildcardName.IsMatch(_segments[segment], path[component]) && Match(path, segment + 1, component + 1);
        }
    }
}
