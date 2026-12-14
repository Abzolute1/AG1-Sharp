using System.Globalization;
using System.Text;

namespace Ag1.Kernel.Skills;

/// <summary>
/// Reads the front matter of a <c>SKILL.md</c> (skills of 2026-12-10): the YAML between a first line of three dashes and the next such
/// line, in the subset skills are written in: <c>key: value</c> at the start of a line, a value plain, in double or single quotes, a
/// <c>|</c> or <c>&gt;</c> block of the indented lines under it, a <c>[a, b]</c> list, or, when the line ends at its colon, a map of
/// indented <c>key: value</c> lines or a list of indented <c>- item</c> lines. It is lenient as the format's guide for clients asks: a
/// value with an unquoted colon is taken as it is, and a line it cannot read is passed over with a note; it never runs, resolves or
/// includes anything. A pure function of the text.
/// </summary>
public static class FrontMatterReader
{
    private const string Fence = "---";

    /// <summary>The front matter and body of <paramref name="text"/>; null, with the reason in plain words, when it has no front matter.</summary>
    public static FrontMatterRead? Read(string text, out string? problem)
    {
        ArgumentNullException.ThrowIfNull(text);
        string[] lines = text.Replace("\r\n", "\n", StringComparison.Ordinal).Split('\n');
        if (lines.Length == 0 || !string.Equals(lines[0].TrimEnd(), Fence, StringComparison.Ordinal))
        {
            problem = "it does not begin with front matter: a line of three dashes, the fields, and another line of three dashes";
            return null;
        }

        int end = Array.FindIndex(lines, 1, static line => line.TrimEnd() is Fence or "...");
        if (end < 0)
        {
            problem = "its front matter is never closed by a second line of three dashes";
            return null;
        }

        var fields = new Dictionary<string, FrontMatterValue>(StringComparer.Ordinal);
        var notes = new List<string>();
        for (int at = 1; at < end;)
        {
            string line = lines[at];
            int number = at + 1;
            at++;
            if (line.Trim().Length == 0 || line.TrimStart().StartsWith('#'))
            {
                continue;
            }

            int colon = line.IndexOf(':', StringComparison.Ordinal);
            string key = colon > 0 ? line[..colon].Trim() : string.Empty;
            if (char.IsWhiteSpace(line[0]) || key.Length == 0 || !key.All(static one => char.IsAsciiLetterOrDigit(one) || one is '-' or '_'))
            {
                notes.Add(string.Create(CultureInfo.InvariantCulture, $"line {number} of the front matter is not a field (name: value), so it was passed over"));
                continue;
            }

            string rest = line[(colon + 1)..].Trim();
            FrontMatterValue value;
            if (rest.Length == 0)
            {
                value = Nested(lines, ref at, end);
            }
            else if (rest[0] is '|' or '>' && rest.Length <= 2 && (rest.Length == 1 || rest[1] is '-' or '+'))
            {
                value = new FrontMatterValue(Block(lines, ref at, end, folded: rest[0] == '>'));
            }
            else
            {
                value = Scalar(rest, key, notes);
            }

            if (fields.ContainsKey(key))
            {
                notes.Add($"the field {key} is given twice; the last one is used");
            }

            fields[key] = value;
        }

        problem = null;
        string body = string.Join('\n', lines[(end + 1)..]).Trim('\n').TrimEnd();
        return new FrontMatterRead(fields, body, notes);
    }

    /// <summary>A value on the field's own line.</summary>
    private static FrontMatterValue Scalar(string rest, string key, List<string> notes)
    {
        if (rest[0] == '"')
        {
            return new FrontMatterValue(DoubleQuoted(rest, key, notes));
        }

        if (rest[0] == '\'')
        {
            int close = rest.LastIndexOf('\'');
            if (close <= 0)
            {
                notes.Add($"the value of {key} opens a quote it never closes; it was taken as it is");
                return new FrontMatterValue(rest[1..]);
            }

            return new FrontMatterValue(rest[1..close].Replace("''", "'", StringComparison.Ordinal));
        }

        if (rest[0] == '[' && rest[^1] == ']')
        {
            return new FrontMatterValue(null, List: [.. rest[1..^1].Split(',').Select(static item => Unquoted(item.Trim())).Where(static item => item.Length > 0)]);
        }

        int comment = rest.IndexOf(" #", StringComparison.Ordinal);
        return new FrontMatterValue((comment >= 0 ? rest[..comment] : rest).TrimEnd());
    }

    private static string DoubleQuoted(string rest, string key, List<string> notes)
    {
        var text = new StringBuilder(rest.Length);
        for (int at = 1; at < rest.Length; at++)
        {
            char one = rest[at];
            if (one == '"')
            {
                return text.ToString();
            }

            if (one == '\\' && at + 1 < rest.Length)
            {
                at++;
                text.Append(rest[at] switch
                {
                    'n' => '\n',
                    't' => '\t',
                    _ => rest[at],
                });
                continue;
            }

            text.Append(one);
        }

        notes.Add($"the value of {key} opens a quote it never closes; it was taken as it is");
        return text.ToString();
    }

    private static string Unquoted(string item) =>
        item.Length >= 2 && ((item[0] == '"' && item[^1] == '"') || (item[0] == '\'' && item[^1] == '\'')) ? item[1..^1] : item;

    /// <summary>The indented lines under a field whose line ends at its colon: a list when they start with <c>- </c>, a map otherwise.</summary>
    private static FrontMatterValue Nested(string[] lines, ref int at, int end)
    {
        var items = new List<string>();
        var entries = new List<KeyValuePair<string, string>>();
        for (; at < end && (lines[at].Trim().Length == 0 || char.IsWhiteSpace(lines[at][0])); at++)
        {
            string line = lines[at].Trim();
            if (line.Length == 0 || line.StartsWith('#'))
            {
                continue;
            }

            if (line.StartsWith('-'))
            {
                items.Add(Unquoted(line[1..].Trim()));
                continue;
            }

            int colon = line.IndexOf(':', StringComparison.Ordinal);
            if (colon > 0)
            {
                entries.Add(new(line[..colon].Trim(), Unquoted(line[(colon + 1)..].Trim())));
            }
        }

        return items.Count > 0 ? new FrontMatterValue(null, List: items) : entries.Count > 0 ? new FrontMatterValue(null, Map: entries) : new FrontMatterValue(string.Empty);
    }

    /// <summary>A <c>|</c> block keeps its lines; a <c>&gt;</c> block folds them, a blank line making a line break.</summary>
    private static string Block(string[] lines, ref int at, int end, bool folded)
    {
        var block = new List<string>();
        for (; at < end && (lines[at].Trim().Length == 0 || char.IsWhiteSpace(lines[at][0])); at++)
        {
            block.Add(lines[at]);
        }

        int indent = block.Where(static line => line.Trim().Length > 0).Select(static line => line.Length - line.TrimStart().Length).DefaultIfEmpty(0).Min();
        string[] kept = [.. block.Select(line => line.Trim().Length == 0 ? string.Empty : line[indent..].TrimEnd())];
        if (!folded)
        {
            return string.Join('\n', kept).Trim('\n');
        }

        var text = new StringBuilder();
        foreach (string line in kept)
        {
            if (line.Length == 0)
            {
                text.Append('\n');
                continue;
            }

            if (text.Length > 0 && text[^1] != '\n')
            {
                text.Append(' ');
            }

            text.Append(line);
        }

        return text.ToString().Trim('\n');
    }
}
