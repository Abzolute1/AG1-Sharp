using System.Text;

namespace Ag1.Cli.Terminal;

/// <summary>
/// Makes text from the model or a tool safe to print in the conversation (design spec §7.10 rule 7):
/// terminal control sequences are removed whole, and every other control character except the line break and
/// the tab is dropped. What is left can put letters on the screen and nothing else: it cannot move the cursor,
/// clear the screen, switch to the alternate screen, set the window title or hide text.
/// </summary>
internal static class Sanitizer
{
    private const char Escape = '\x1b';

    public static string Clean(string text)
    {
        if (!text.AsSpan().ContainsAnyInRange('\0', '\x1f') && !text.AsSpan().ContainsAnyInRange('\x7f', '\x9f') && !HasFormatControls(text))
        {
            return text;
        }

        var clean = new StringBuilder(text.Length);
        int at = 0;
        while (at < text.Length)
        {
            char c = text[at];
            if (c == Escape)
            {
                at = SkipSequence(text, at);
            }
            else
            {
                if (c is '\n' or '\t' || !(char.IsControl(c) || IsFormatControl(c)))
                {
                    clean.Append(c);
                }

                at++;
            }
        }

        return clean.ToString();
    }

    /// <summary>Characters that change the direction or visibility of the text around them.</summary>
    public static bool IsFormatControl(char c) => c is (>= '\u200b' and <= '\u200f') or (>= '\u202a' and <= '\u202e') or (>= '\u2066' and <= '\u2069') or '\ufeff';

    private static bool HasFormatControls(string text)
    {
        foreach (char c in text)
        {
            if (IsFormatControl(c))
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>The index after the escape sequence that starts at <paramref name="start"/>.</summary>
    private static int SkipSequence(string text, int start)
    {
        int at = start + 1;
        if (at >= text.Length)
        {
            return at;
        }

        switch (text[at])
        {
            case '[':
                // A control sequence: parameters and intermediates, then one final character.
                at++;
                while (at < text.Length && text[at] is >= '\x20' and <= '\x3f')
                {
                    at++;
                }

                return Math.Min(text.Length, at + 1);
            case ']' or 'P' or '_' or '^' or 'X':
                // A string sequence: everything up to the bell or the string terminator.
                at++;
                while (at < text.Length && text[at] != '\a' && !(text[at] == Escape && at + 1 < text.Length && text[at + 1] == '\\'))
                {
                    at++;
                }

                return at >= text.Length ? at : text[at] == '\a' ? at + 1 : at + 2;
            default:
                return at + 1;
        }
    }
}
