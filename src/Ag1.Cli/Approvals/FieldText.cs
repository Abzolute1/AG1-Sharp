using System.Globalization;
using System.Text;
using Ag1.Cli.Terminal;

namespace Ag1.Cli.Approvals;

/// <summary>
/// Turns the value of an approval field into the lines that are shown for it (design spec §7.10 rule 2).
/// Every character of the value is shown: a printable one as itself, a line break as a visible mark at the end
/// of its line, and every other control character as a visible escape. Nothing of the value reaches the
/// terminal as a control character, so the value cannot leave its field or draw anything of its own. In plain
/// form, for the script path's output (revision 19, S-P3-42), nothing is highlighted: a control character is
/// named in angle brackets (<c>⟨ESC⟩</c>, <c>⟨TAB⟩</c>, <c>⟨CR⟩</c>, <c>⟨U+202E⟩</c>), and the bracket and the
/// line-break mark are named too where the value holds them, so every escape reads one way only and a path keeps
/// its backslashes as they are.
/// </summary>
internal static class FieldText
{
    /// <summary>What marks a line break of the value.</summary>
    public const string LineBreak = "\u21b5";

    /// <summary>Switches the highlight of an escape on and off; the value itself can never contain these.</summary>
    public const string HighlightOn = "\x1b[7m";

    /// <summary>Ends the highlight of an escape.</summary>
    public const string HighlightOff = "\x1b[27m";

    /// <summary>The display lines of <paramref name="value"/>, each at most <paramref name="width"/> columns of the value's own characters.</summary>
    public static IReadOnlyList<string> Lines(string value, int width) => Lines(value, width, plain: false);

    /// <summary>
    /// The lines of <paramref name="value"/> as plain text, unwrapped: every character shown, one line per line of
    /// the value, each line break marked at its end.
    /// </summary>
    public static IReadOnlyList<string> PlainLines(string value) => Lines(value, int.MaxValue, plain: true);

    private static List<string> Lines(string value, int width, bool plain)
    {
        var lines = new List<string>();
        var line = new StringBuilder();
        int columns = 0;
        for (int at = 0; at < value.Length; at++)
        {
            char c = value[at];
            if (c == '\r' && at + 1 < value.Length && value[at + 1] == '\n')
            {
                continue;
            }

            string shown = c == '\n' ? (plain ? LineBreak : Highlight(LineBreak)) : plain ? ShowPlain(c) : Show(c);
            int cost = c == '\n' ? 1 : plain ? ShowPlain(c).Length : Cost(c);
            if (columns + cost > width)
            {
                lines.Add(line.ToString());
                line.Clear();
                columns = 0;
            }

            line.Append(shown);
            columns += cost;
            if (c == '\n')
            {
                lines.Add(line.ToString());
                line.Clear();
                columns = 0;
            }
        }

        if (line.Length > 0 || lines.Count == 0)
        {
            lines.Add(line.ToString());
        }

        return lines;
    }

    private static bool IsUnsafe(char c) => char.IsControl(c) || Sanitizer.IsFormatControl(c);

    private static string Show(char c) => IsUnsafe(c) ? Highlight(Name(c)) : c.ToString();

    /// <summary>A character in plain form: a control character, the opening bracket and the line-break mark are named.</summary>
    private static string ShowPlain(char c) => c switch
    {
        '\t' => "\u27e8TAB\u27e9",
        '\r' => "\u27e8CR\u27e9",
        '\x1b' => "\u27e8ESC\u27e9",
        '\u27e8' or '\u21b5' => string.Create(CultureInfo.InvariantCulture, $"\u27e8U+{(int)c:X4}\u27e9"),
        _ => IsUnsafe(c) ? string.Create(CultureInfo.InvariantCulture, $"\u27e8U+{(int)c:X4}\u27e9") : c.ToString(),
    };

    private static int Cost(char c) => IsUnsafe(c) ? Name(c).Length : 1;

    private static string Highlight(string text) => HighlightOn + text + HighlightOff;

    private static string Name(char c) => c switch
    {
        '\t' => "\\t",
        '\r' => "\\r",
        '\x1b' => "\\e",
        _ => string.Create(CultureInfo.InvariantCulture, $"\\u{(int)c:x4}"),
    };
}
