using System.Globalization;

namespace Ag1.Desktop.Presentation.Text;

/// <summary>
/// What one line of a model's Markdown starts with, for <see cref="MarkdownBlockReader"/>: its quotation marks and indent, a
/// fence, a bare SVG drawing, a heading, a rule, a list's marker and a task's box, and a table's delimiter row and cells.
/// </summary>
internal static class MarkdownLines
{
    /// <summary>The mark of a bare drawing read as a fence: it closes on a line holding <c>&lt;/svg&gt;</c>, which it keeps.</summary>
    public const char SvgMark = '<';

    /// <summary>Takes up to <paramref name="most"/> quotation marks (<c>&gt;</c>, each after up to three spaces) off the line's start.</summary>
    public static (int Depth, string Remainder) Quotes(string line, int most)
    {
        int depth = 0;
        int at = 0;
        while (depth < most)
        {
            int spaces = 0;
            while (spaces < 3 && at + spaces < line.Length && line[at + spaces] == ' ')
            {
                spaces++;
            }

            if (at + spaces >= line.Length || line[at + spaces] != '>')
            {
                break;
            }

            at += spaces + 1;
            if (at < line.Length && line[at] == ' ')
            {
                at++;
            }

            depth++;
        }

        return (depth, depth == 0 ? line : line[at..]);
    }

    /// <summary>The line's indent in columns, a tab to the next multiple of four, and where its text starts.</summary>
    public static int Indent(string line, out int start)
    {
        int columns = 0;
        start = 0;
        while (start < line.Length && line[start] is ' ' or '\t')
        {
            columns = line[start] == '\t' ? columns + 4 - (columns % 4) : columns + 1;
            start++;
        }

        return columns;
    }

    /// <summary>The line without up to <paramref name="columns"/> columns of its indent.</summary>
    public static string Unindent(string line, int columns)
    {
        int taken = 0;
        int at = 0;
        while (at < line.Length && taken < columns && line[at] is ' ' or '\t')
        {
            taken = line[at] == '\t' ? taken + 4 - (taken % 4) : taken + 1;
            at++;
        }

        return line[at..];
    }

    /// <summary>A fence's opening: three or more backticks or tildes, and the language after them.</summary>
    public static bool TryFence(string content, out char mark, out int length, out string language)
    {
        mark = content.Length > 0 ? content[0] : '\0';
        length = 0;
        language = string.Empty;
        if (mark is not ('`' or '~'))
        {
            return false;
        }

        while (length < content.Length && content[length] == mark)
        {
            length++;
        }

        string info = content[length..].Trim();
        if (length < 3 || (mark == '`' && info.Contains('`', StringComparison.Ordinal)))
        {
            return false;
        }

        int space = info.IndexOfAny([' ', '\t', '{']);
        language = space < 0 ? info : info[..space];
        return true;
    }

    /// <summary>
    /// The start of an SVG drawing written outside a fence: <c>&lt;svg</c> in any case, then a space, a <c>&gt;</c>, a <c>/</c>
    /// or the line's end. It reads as code until a line holding <c>&lt;/svg&gt;</c>; its mark is <see cref="SvgMark"/>.
    /// </summary>
    public static bool IsBareSvg(string content) =>
        content.StartsWith("<svg", StringComparison.OrdinalIgnoreCase) && (content.Length == 4 || content[4] is ' ' or '\t' or '>' or '/');

    /// <summary>Whether a bare drawing's first line is the whole drawing: it closes itself or holds <c>&lt;/svg&gt;</c>.</summary>
    public static bool IsWholeSvg(string content)
    {
        int end = content.IndexOf('>', StringComparison.Ordinal);
        return (end > 0 && content[end - 1] == '/') || Closes(content, SvgMark, 0);
    }

    /// <summary>
    /// Whether <paramref name="line"/> closes a fence of <paramref name="length"/> <paramref name="mark"/>s, or, for a bare
    /// drawing's <see cref="SvgMark"/>, holds <c>&lt;/svg&gt;</c>.
    /// </summary>
    public static bool Closes(string line, char mark, int length)
    {
        if (mark == SvgMark)
        {
            return line.Contains("</svg>", StringComparison.OrdinalIgnoreCase);
        }

        int indent = Indent(line, out int start);
        if (indent > 3)
        {
            return false;
        }

        int run = 0;
        while (start + run < line.Length && line[start + run] == mark)
        {
            run++;
        }

        return run >= length && line.AsSpan(start + run).IsWhiteSpace();
    }

    /// <summary>A heading: one to six <c>#</c>, then a space or the end; its text without closing <c>#</c>s.</summary>
    public static bool TryHeading(string content, out int level, out string text)
    {
        level = 0;
        text = string.Empty;
        while (level < content.Length && content[level] == '#')
        {
            level++;
        }

        if (level is < 1 or > 6 || (level < content.Length && content[level] is not (' ' or '\t')))
        {
            return false;
        }

        text = content[level..].Trim();
        string closed = text.TrimEnd('#');
        if (closed.Length == 0 || closed[^1] is ' ' or '\t')
        {
            text = closed.Trim();
        }

        return true;
    }

    /// <summary>A rule: three or more <c>-</c>, <c>*</c> or <c>_</c> of one kind, with spaces between them only.</summary>
    public static bool IsRule(string content)
    {
        if (content.Length < 3 || content[0] is not ('-' or '*' or '_'))
        {
            return false;
        }

        int marks = 0;
        foreach (char c in content)
        {
            if (c == content[0])
            {
                marks++;
            }
            else if (c is not (' ' or '\t'))
            {
                return false;
            }
        }

        return marks >= 3;
    }

    /// <summary>
    /// A list's marker: <c>-</c>, <c>*</c> or <c>+</c>, or one to nine digits and <c>.</c> or <c>)</c>, followed by a space
    /// or the end; the item's text after it, and a task's box at its start.
    /// </summary>
    public static bool TryMarker(string content, out bool ordered, out int number, out string text, out bool? box)
    {
        ordered = false;
        number = 0;
        text = string.Empty;
        box = null;
        int after;
        if (content.Length > 0 && content[0] is '-' or '*' or '+')
        {
            after = 1;
        }
        else
        {
            int digits = 0;
            while (digits < content.Length && char.IsAsciiDigit(content[digits]))
            {
                digits++;
            }

            if (digits is < 1 or > 9 || digits >= content.Length || content[digits] is not ('.' or ')'))
            {
                return false;
            }

            ordered = true;
            number = int.Parse(content.AsSpan(0, digits), NumberStyles.None, CultureInfo.InvariantCulture);
            after = digits + 1;
        }

        if (after < content.Length && content[after] is not (' ' or '\t'))
        {
            return false;
        }

        text = content[after..].Trim();
        if (text.Length >= 3 && text[0] == '[' && text[2] == ']' && text[1] is ' ' or 'x' or 'X' && (text.Length == 3 || text[3] == ' '))
        {
            box = text[1] != ' ';
            text = text[3..].Trim();
        }

        return true;
    }

    /// <summary>A table's delimiter row, such as <c>| :-- | :-: | --: |</c>, and the alignment of each of its columns.</summary>
    public static bool TryDelimiterRow(string content, out IReadOnlyList<MarkdownAlignment> alignments)
    {
        alignments = [];
        if (!content.Contains('-', StringComparison.Ordinal) || content.AsSpan().ContainsAnyExcept("|:- \t"))
        {
            return false;
        }

        var found = new List<MarkdownAlignment>();
        foreach (string cell in Cells(content))
        {
            string mark = cell.Trim();
            if (mark.Length == 0 || mark.Trim(':').Length == 0 || mark.Trim(':').AsSpan().ContainsAnyExcept('-'))
            {
                return false;
            }

            found.Add((mark[0] == ':', mark[^1] == ':') switch
            {
                (true, true) => MarkdownAlignment.Center,
                (true, false) => MarkdownAlignment.Left,
                (false, true) => MarkdownAlignment.Right,
                _ => MarkdownAlignment.None,
            });
        }

        alignments = found;
        return found.Count > 0 && (found.Count > 1 || content.Contains('|', StringComparison.Ordinal));
    }

    /// <summary>A row's cells: split at each <c>|</c> not escaped and not in a code span, without the outer pipes.</summary>
    public static IReadOnlyList<string> Cells(string row)
    {
        string trimmed = row.Trim();
        if (trimmed.StartsWith('|'))
        {
            trimmed = trimmed[1..];
        }

        if (trimmed.EndsWith('|') && !trimmed.EndsWith("\\|", StringComparison.Ordinal))
        {
            trimmed = trimmed[..^1];
        }

        var cells = new List<string>();
        var cell = new System.Text.StringBuilder();
        bool code = false;
        for (int index = 0; index < trimmed.Length; index++)
        {
            char c = trimmed[index];
            if (c == '\\' && index + 1 < trimmed.Length && trimmed[index + 1] == '|')
            {
                cell.Append('|');
                index++;
            }
            else if (c == '|' && !code)
            {
                cells.Add(cell.ToString().Trim());
                cell.Clear();
            }
            else
            {
                code ^= c == '`';
                cell.Append(c);
            }
        }

        cells.Add(cell.ToString().Trim());
        return cells;
    }
}
