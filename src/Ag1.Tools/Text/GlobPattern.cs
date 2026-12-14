using System.Globalization;
using Ag1.Domain.Errors;

namespace Ag1.Tools.Text;

/// <summary>
/// A file-name pattern of the <c>find</c> and <c>grep</c> tools. <c>*</c> stands for any characters within one
/// name, <c>?</c> for one character, a whole component <c>**</c> for any number of directories, and <c>{a,b}</c> for
/// either alternative (nested braces too, at most <see cref="MaxAlternatives"/> patterns in all). A pattern, or an
/// alternative, without a slash is tried against the file name alone, at any depth; one with a slash against the whole
/// path below the directory searched. Letter case is ignored, as the file system ignores it.
/// </summary>
public sealed class GlobPattern
{
    /// <summary>The most patterns the braces of one glob may expand to.</summary>
    public const int MaxAlternatives = 64;

    private const int MaxLength = 1_024;
    private const string AnyDirectories = "**";
    private const string Usage = "A glob is a relative pattern such as '*.cs', 'src/**/*.md' or '*.{cs,csproj}'";

    private readonly string[][] _alternatives;

    private GlobPattern(string[][] alternatives) => _alternatives = alternatives;

    /// <summary>Parses <paramref name="pattern"/>.</summary>
    /// <exception cref="ToolException"><see cref="ErrorCodes.ToolArgumentsInvalid"/>: the pattern is empty, too long, rooted, has an empty or dotted component, unbalanced braces, or expands to too many patterns.</exception>
    public static GlobPattern Parse(string pattern)
    {
        ArgumentNullException.ThrowIfNull(pattern);
        if (pattern.Length is 0 or > MaxLength)
        {
            throw Invalid(".");
        }

        List<string> expanded = Expand(pattern.Replace('\\', '/'));
        var alternatives = new string[expanded.Count][];
        for (int index = 0; index < expanded.Count; index++)
        {
            string[] segments = expanded[index].Split('/');
            if (!segments.All(static segment => segment.Length > 0 && segment is not ("." or "..") && !segment.Contains(':', StringComparison.Ordinal)))
            {
                throw Invalid(expanded.Count == 1 ? "." : $": '{expanded[index]}' is not one.");
            }

            alternatives[index] = segments.Length == 1 ? [AnyDirectories, segments[0]] : segments;
        }

        return new GlobPattern(alternatives);
    }

    /// <summary>Whether the path, given relative to the directory searched with <c>/</c> between components, matches.</summary>
    public bool IsMatch(string relativePath)
    {
        ArgumentNullException.ThrowIfNull(relativePath);
        string[] path = relativePath.Split('/');
        return _alternatives.Any(segments => Match(segments, path, 0, 0));
    }

    /// <summary>The patterns a glob's braces stand for, in order. A glob without braces is itself.</summary>
    private static List<string> Expand(string pattern)
    {
        int open = pattern.IndexOf('{', StringComparison.Ordinal);
        if (open < 0)
        {
            return pattern.Contains('}', StringComparison.Ordinal) ? throw Invalid(": a '}' has no '{'.") : [pattern];
        }

        // The brace that closes the first one, and the commas at its own level.
        int depth = 0;
        int close = -1;
        var commas = new List<int>();
        for (int at = open; at < pattern.Length && close < 0; at++)
        {
            switch (pattern[at])
            {
                case '{':
                    depth++;
                    break;
                case '}':
                    close = --depth == 0 ? at : close;
                    break;
                case ',' when depth == 1:
                    commas.Add(at);
                    break;
            }
        }

        if (close < 0)
        {
            throw Invalid(": a '{' is not closed.");
        }

        string head = pattern[..open];
        string tail = pattern[(close + 1)..];
        int start = open + 1;
        var result = new List<string>();
        foreach (int end in commas.Append(close))
        {
            foreach (string expanded in Expand(head + pattern[start..end] + tail))
            {
                result.Add(expanded);
                if (result.Count > MaxAlternatives)
                {
                    throw Invalid(string.Create(CultureInfo.InvariantCulture, $": its braces stand for more than {MaxAlternatives} patterns."));
                }
            }

            start = end + 1;
        }

        return result;
    }

    private static ToolException Invalid(string why) => new(ErrorCodes.ToolArgumentsInvalid, Usage + why);

    private static bool Match(string[] segments, string[] path, int segment, int component)
    {
        if (segment == segments.Length)
        {
            return component == path.Length;
        }

        if (string.Equals(segments[segment], AnyDirectories, StringComparison.Ordinal))
        {
            for (int skip = component; skip <= path.Length; skip++)
            {
                if (Match(segments, path, segment + 1, skip))
                {
                    return true;
                }
            }

            return false;
        }

        return component < path.Length && WildcardName.IsMatch(segments[segment], path[component], classes: false) && Match(segments, path, segment + 1, component + 1);
    }
}
