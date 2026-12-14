using System.Text;
using System.Text.RegularExpressions;

namespace Ag1.ToolHost.Tests.Support;

/// <summary>
/// A second implementation of <c>grep</c> and <c>find</c>, written with the ordinary file APIs and without any of
/// the tool host's code, to compare the tools against (design spec AC-3.10).
/// </summary>
internal static class SearchReference
{
    /// <summary>The files below <paramref name="directory"/>: each directory's entries by name, a directory's content before the entry after it; <c>.git</c> left out.</summary>
    public static IEnumerable<string> Files(string directory, string prefix = "")
    {
        foreach (string entry in Directory.EnumerateFileSystemEntries(directory).OrderBy(static path => Path.GetFileName(path), StringComparer.Ordinal))
        {
            string name = Path.GetFileName(entry);
            if (File.GetAttributes(entry).HasFlag(FileAttributes.ReparsePoint))
            {
                continue;
            }

            if (!Directory.Exists(entry))
            {
                yield return prefix + name;
            }
            else if (!string.Equals(name, ".git", StringComparison.OrdinalIgnoreCase))
            {
                foreach (string below in Files(entry, prefix + name + "/"))
                {
                    yield return below;
                }
            }
        }
    }

    /// <summary>The paths, relative to <paramref name="root"/>, of the files below <paramref name="path"/> that match <paramref name="glob"/>.</summary>
    public static List<string> Find(string root, string glob, string? path)
    {
        Regex pattern = GlobToRegex(glob);
        string start = path is null ? root : Path.Combine(root, path);
        return [.. Files(start).Where(relative => pattern.IsMatch(relative)).Select(relative => path is null ? relative : path + "/" + relative)];
    }

    /// <summary>The matching lines as <c>(file, line number, text)</c>, in the order the files are walked.</summary>
    public static List<(string File, int Line, string Text)> Grep(string root, string expression, string? path, string? glob, bool ignoreCase)
    {
        var regex = new Regex(expression, RegexOptions.CultureInvariant | (ignoreCase ? RegexOptions.IgnoreCase : RegexOptions.None), TimeSpan.FromSeconds(10));
        Regex? filter = glob is null ? null : GlobToRegex(glob);
        string start = path is null ? root : Path.Combine(root, path);
        IEnumerable<(string Relative, string Full)> files = File.Exists(start)
            ? [(Path.GetFileName(start), path!)]
            : Files(start).Select(relative => (relative, path is null ? relative : path + "/" + relative));
        var matches = new List<(string, int, string)>();
        foreach ((string relative, string full) in files)
        {
            if (filter is not null && !filter.IsMatch(relative))
            {
                continue;
            }

            string[] lines = File.ReadAllText(Path.Combine(root, full), Encoding.UTF8).Split('\n');
            int count = lines[^1].Length == 0 ? lines.Length - 1 : lines.Length;
            for (int index = 0; index < count; index++)
            {
                string line = lines[index].TrimEnd('\r');
                if (regex.IsMatch(line))
                {
                    matches.Add((full, index + 1, line));
                }
            }
        }

        return matches;
    }

    /// <summary>A glob as a regular expression over a path with <c>/</c> between components; without a slash it is tried on the file name alone.</summary>
    private static Regex GlobToRegex(string glob)
    {
        string normal = glob.Replace('\\', '/');
        var expression = new StringBuilder(normal.Contains('/', StringComparison.Ordinal) ? "^" : "^(?:.*/)?");
        string[] segments = normal.Split('/');
        for (int index = 0; index < segments.Length; index++)
        {
            bool last = index == segments.Length - 1;
            if (string.Equals(segments[index], "**", StringComparison.Ordinal))
            {
                expression.Append(last ? ".*" : "(?:[^/]+/)*");
                continue;
            }

            foreach (char c in segments[index])
            {
                expression.Append(c switch
                {
                    '*' => "[^/]*",
                    '?' => "[^/]",
                    _ => Regex.Escape(c.ToString()),
                });
            }

            expression.Append(last ? string.Empty : "/");
        }

        return new Regex(expression.Append('$').ToString(), RegexOptions.CultureInvariant | RegexOptions.IgnoreCase, TimeSpan.FromSeconds(10));
    }
}
