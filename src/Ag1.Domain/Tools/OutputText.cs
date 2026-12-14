using System.Text;

namespace Ag1.Domain.Tools;

/// <summary>
/// What a command printed, as the model is shown it (2026-12-11). A terminal makes text of a command's bytes that a log does not: it
/// draws colours and moves its cursor at escape sequences, writes over a line at a carriage return, and hides control characters. Shown
/// raw, those bytes are noise to the model and cost far more than their length once a request escapes them (a NUL becomes six
/// bytes); a progress bar that writes over one line a thousand times shows its first state, not its last. And some Windows programs
/// (<c>wsl --list</c>, <c>cmd /u</c>) write UTF-16, which read as UTF-8 is every other character a NUL.
/// </summary>
/// <remarks>
/// The whole output is stored as the command wrote it; only what is shown is cleaned, and cleaning never makes a text longer.
/// </remarks>
public static class OutputText
{
    /// <summary>What a run of control characters becomes: the mark a byte that is not text becomes when decoded.</summary>
    public const char Mark = '\uFFFD';

    private const char Escape = '\u001B';

    /// <summary>
    /// The encoding <paramref name="start"/>, the first bytes of an output, is in, and how long its byte order mark is: UTF-16 by its
    /// mark, or without one when nearly every byte at odd places (little endian) or at even places (big endian) is zero, as ASCII written
    /// in UTF-16 is; UTF-8 otherwise.
    /// </summary>
    public static Encoding Of(ReadOnlySpan<byte> start, out int preamble)
    {
        preamble = 0;
        if (start.StartsWith((ReadOnlySpan<byte>)[0xEF, 0xBB, 0xBF]))
        {
            preamble = 3;
            return Encoding.UTF8;
        }

        if (start.StartsWith((ReadOnlySpan<byte>)[0xFF, 0xFE]) || start.StartsWith((ReadOnlySpan<byte>)[0xFE, 0xFF]))
        {
            preamble = 2;
            return start[0] == 0xFF ? Encoding.Unicode : Encoding.BigEndianUnicode;
        }

        int pairs = Math.Min(start.Length, 4096) / 2;
        if (pairs < 8)
        {
            return Encoding.UTF8;
        }

        int evenZero = 0;
        int oddZero = 0;
        for (int pair = 0; pair < pairs; pair++)
        {
            evenZero += start[2 * pair] == 0 ? 1 : 0;
            oddZero += start[(2 * pair) + 1] == 0 ? 1 : 0;
        }

        return oddZero * 10 >= pairs * 9 && evenZero * 10 <= pairs ? Encoding.Unicode
            : evenZero * 10 >= pairs * 9 && oddZero * 10 <= pairs ? Encoding.BigEndianUnicode
            : Encoding.UTF8;
    }

    /// <summary>
    /// What a command printed as a terminal shows it: each line as <see cref="Overwritten"/> gives it, then <see cref="Clean"/>. A
    /// progress bar that wrote over its line a thousand times shows its last state. Never longer than <paramref name="text"/>, and never
    /// more lines.
    /// </summary>
    public static string Terminal(string text)
    {
        ArgumentNullException.ThrowIfNull(text);
        if (!NeedsCleaning(text))
        {
            return text;
        }

        string[] lines = text.Split('\n');
        for (int index = 0; index < lines.Length; index++)
        {
            // A carriage return that ends a line moves nothing on screen: one stays before a line feed, as Windows writes it.
            string line = lines[index];
            lines[index] = Overwritten(line).TrimEnd('\r') + (line.EndsWith('\r') && index < lines.Length - 1 ? "\r" : string.Empty);
        }

        return Clean(string.Join('\n', lines));
    }

    /// <summary>
    /// <paramref name="text"/> as it is shown: escape sequences (colours, cursor moves, titles) left out, and every run of control
    /// characters but tab, line feed and a carriage return before one made one <see cref="Mark"/>. Never longer than
    /// <paramref name="text"/>, and never more lines.
    /// </summary>
    public static string Clean(string text)
    {
        ArgumentNullException.ThrowIfNull(text);
        if (!NeedsCleaning(text))
        {
            return text;
        }

        var shown = new StringBuilder(text.Length);
        for (int index = 0; index < text.Length; index++)
        {
            char one = text[index];
            if (one == Escape)
            {
                index = SequenceEnd(text, index);
            }
            else if (one == '\r' && index + 1 < text.Length && text[index + 1] == '\n')
            {
                shown.Append(one);
            }
            else if (IsControl(one))
            {
                if (shown.Length == 0 || shown[^1] != Mark)
                {
                    shown.Append(Mark);
                }
            }
            else
            {
                shown.Append(one);
            }
        }

        return shown.ToString();
    }

    /// <summary>
    /// What a terminal shows last of one line, <paramref name="line"/> without its line feed: the text after its last carriage return,
    /// since what came before was written over. The carriage returns that end the line are not counted, and stay.
    /// </summary>
    public static string Overwritten(string line)
    {
        ArgumentNullException.ThrowIfNull(line);
        string trimmed = line.TrimEnd('\r');
        int last = trimmed.LastIndexOf('\r');
        return last < 0 ? line : string.Concat(trimmed.AsSpan(last + 1), line.AsSpan(trimmed.Length));
    }

    private static bool IsControl(char one) => (one < ' ' && one is not ('\t' or '\n')) || one == '\u007F';

    private static bool NeedsCleaning(string text)
    {
        foreach (char one in text)
        {
            if (one == Escape || IsControl(one))
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>The index of the last character of the escape sequence that starts at <paramref name="start"/>; one cut short ends the text.</summary>
    private static int SequenceEnd(string text, int start)
    {
        int index = start + 1;
        if (index >= text.Length)
        {
            return start;
        }

        switch (text[index])
        {
            case '[':
                // CSI: parameters and intermediates, then one final character from '@' to '~'.
                for (index++; index < text.Length; index++)
                {
                    if (text[index] is >= '@' and <= '~')
                    {
                        return index;
                    }

                    if (text[index] is < ' ' or > '?')
                    {
                        return index - 1;
                    }
                }

                return text.Length - 1;
            case ']' or 'P' or '_' or '^':
                // OSC and the other strings: to a BEL or to ESC \.
                for (index++; index < text.Length; index++)
                {
                    if (text[index] == '\u0007')
                    {
                        return index;
                    }

                    if (text[index] == Escape && index + 1 < text.Length && text[index + 1] == '\\')
                    {
                        return index + 1;
                    }
                }

                return text.Length - 1;
            default:
                // Two characters: ESC and one more, such as ESC 7 or ESC M; a control character after ESC is not taken with it.
                return text[index] < ' ' ? start : index;
        }
    }
}
