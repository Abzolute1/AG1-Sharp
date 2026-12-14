using System.Net;
using System.Text;

namespace Ag1.Host.Events;

/// <summary>
/// The drawings an answer gives as code (row D-P8-118): each fenced block whose language is <c>svg</c> or <c>xml</c> and whose code holds
/// an <c>svg</c> element, as the transcript draws one (D-P8-77); a block the answer left open counts only once it ends with its closing
/// tag. Reading is linear in the text.
/// </summary>
internal static class AnswerDrawings
{
    private const int MaxTitle = 120;

    /// <summary>The SVG text of each drawing of <paramref name="markdown"/>, in order.</summary>
    public static IReadOnlyList<string> Of(string markdown)
    {
        ArgumentNullException.ThrowIfNull(markdown);
        var found = new List<string>();
        if (!markdown.Contains("<svg", StringComparison.OrdinalIgnoreCase))
        {
            return found;
        }

        char mark = '\0';
        int length = 0;
        bool drawing = false;
        var code = new StringBuilder();
        foreach (string line in markdown.Replace("\r\n", "\n", StringComparison.Ordinal).Split('\n'))
        {
            (char lineMark, int lineLength, string info) = Fence(line);
            if (length == 0)
            {
                if (lineLength > 0)
                {
                    (mark, length, drawing) = (lineMark, lineLength, info.Split(' ', 2)[0].ToLowerInvariant() is "svg" or "xml");
                    code.Clear();
                }

                continue;
            }

            if (lineMark == mark && lineLength >= length && info.Length == 0)
            {
                Take(code.ToString(), drawing, whole: true, found);
                length = 0;
                continue;
            }

            code.Append(line).Append('\n');
        }

        if (length > 0)
        {
            Take(code.ToString(), drawing, whole: false, found);
        }

        return found;
    }

    /// <summary>The drawing's own title, its first <c>title</c> element's text; null when it has none.</summary>
    public static string? Title(string svg)
    {
        ArgumentNullException.ThrowIfNull(svg);
        int open = svg.IndexOf("<title", StringComparison.OrdinalIgnoreCase);
        int start = open < 0 ? -1 : svg.IndexOf('>', open);
        int end = start < 0 ? -1 : svg.IndexOf("</title>", start, StringComparison.OrdinalIgnoreCase);
        if (end < 0 || end - start > MaxTitle * 4)
        {
            return null;
        }

        string title = string.Join(' ', WebUtility.HtmlDecode(svg[(start + 1)..end]).Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));
        return title.Length == 0 ? null : title.Length <= MaxTitle ? title : title[..(MaxTitle - 1)] + "…";
    }

    private static void Take(string code, bool drawing, bool whole, List<string> found)
    {
        if (drawing && code.Contains("<svg", StringComparison.OrdinalIgnoreCase) && (whole || code.TrimEnd().EndsWith("</svg>", StringComparison.OrdinalIgnoreCase)))
        {
            found.Add(code.TrimEnd('\n'));
        }
    }

    /// <summary>The fence <paramref name="line"/> is: up to three spaces, then three or more backticks or tildes, and its info; length 0 when none.</summary>
    private static (char Mark, int Length, string Info) Fence(string line)
    {
        string trimmed = line.TrimStart(' ');
        if (line.Length - trimmed.Length > 3 || trimmed.Length < 3 || trimmed[0] is not ('`' or '~'))
        {
            return ('\0', 0, string.Empty);
        }

        int length = 0;
        while (length < trimmed.Length && trimmed[length] == trimmed[0])
        {
            length++;
        }

        string info = trimmed[length..].Trim();
        return length < 3 || (trimmed[0] == '`' && info.Contains('`', StringComparison.Ordinal)) ? ('\0', 0, string.Empty) : (trimmed[0], length, info);
    }
}
