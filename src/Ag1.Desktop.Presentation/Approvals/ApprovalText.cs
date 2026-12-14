using System.Globalization;
using System.Text;

namespace Ag1.Desktop.Presentation.Approvals;

/// <summary>
/// A field's value as the approval dialog shows it (design spec §7.10 rule 2; plan revision 83, design notes
/// C28), named as the CLI's plain form names it: every character shown; a line feed as <c>↵</c> at the end of its line; a tab,
/// a carriage return and an escape as <c>⟨TAB⟩</c>, <c>⟨CR⟩</c> and <c>⟨ESC⟩</c>; every other control or format character as
/// <c>⟨U+XXXX⟩</c>; and the escape's own bracket and the line-break mark named too where the value holds them, so that an escape
/// reads one way only and nothing in the value can draw anything of its own.
/// </summary>
public static class ApprovalText
{
    /// <summary>What marks a line break of the value.</summary>
    public const string LineBreak = "↵";

    /// <summary>The text shown for <paramref name="value"/>: one line per line of the value, each line break marked at its end.</summary>
    public static string Shown(string value)
    {
        ArgumentNullException.ThrowIfNull(value);
        var shown = new StringBuilder(value.Length + 16);
        for (int at = 0; at < value.Length; at++)
        {
            char c = value[at];
            if (c == '\n')
            {
                shown.Append('↵').Append('\n');
                continue;
            }

            if (char.IsHighSurrogate(c) && at + 1 < value.Length && char.IsLowSurrogate(value[at + 1]))
            {
                shown.Append(c).Append(value[++at]);
                continue;
            }

            shown.Append(c switch
            {
                '\t' => "⟨TAB⟩",
                '\r' => "⟨CR⟩",
                '\x1b' => "⟨ESC⟩",
                '⟨' or '↵' => Named(c),
                _ when IsUnsafe(c) => Named(c),
                _ => c.ToString(),
            });
        }

        return shown.ToString();
    }

    /// <summary>Whether a character is a control or format character, or half of a pair that has no other half.</summary>
    public static bool IsUnsafe(char c) =>
        char.GetUnicodeCategory(c) is UnicodeCategory.Control or UnicodeCategory.Format or UnicodeCategory.LineSeparator or UnicodeCategory.ParagraphSeparator or UnicodeCategory.Surrogate;

    private static string Named(char c) => string.Create(CultureInfo.InvariantCulture, $"⟨U+{(int)c:X4}⟩");
}
