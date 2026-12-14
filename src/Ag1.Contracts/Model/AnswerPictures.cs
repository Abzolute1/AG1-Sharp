using System.Text;
using Ag1.Domain.Primitives;

namespace Ag1.Contracts.Model;

/// <summary>
/// The pictures an answer names (images out of 2026-12-05, row D-P8-110): each Markdown image, <c>![caption](address)</c>, outside code,
/// read with the address rules the desktop's Markdown reader uses (an address in angle brackets, or one without spaces whose
/// parentheses balance; backslash escapes; an optional title), so the Host keeps a picture under the key the desktop looks it up by.
/// Reading is linear in the text.
/// </summary>
public static class AnswerPictures
{
    /// <summary>The most pictures one answer shows; those after are said to be left out.</summary>
    public const int MostPerAnswer = 16;

    /// <summary>The longest address read, as the desktop reads a link's: longer is text.</summary>
    public const int MaxAddress = 2048;

    /// <summary>The longest <c>data:</c> address taken: 512 KiB of characters, about 384 KiB of picture.</summary>
    public const int MaxDataAddress = 512 * 1024;

    /// <summary>The longest <c>data:</c> address read at all; between <see cref="MaxDataAddress"/> and this it is said to be too large.</summary>
    public const int MaxDataScan = 1024 * 1024;

    /// <summary>The prefix of the key of a picture the model returned itself, before its number from 1.</summary>
    public const string ModelImage = "model-image:";

    private const int MaxCaption = 1_000;

    /// <summary>Each picture <paramref name="markdown"/> names, in order: its caption as written and its address with escapes undone.</summary>
    public static IReadOnlyList<(string Caption, string Target)> Find(string markdown)
    {
        ArgumentNullException.ThrowIfNull(markdown);
        var found = new List<(string, string)>();
        if (!markdown.Contains("![", StringComparison.Ordinal))
        {
            return found;
        }

        var fence = new Fence();
        int at = 0;
        while (at < markdown.Length)
        {
            int end = markdown.IndexOf('\n', at);
            end = end < 0 ? markdown.Length : end;
            if (!fence.Turns(markdown.AsSpan(at, end - at)) && !fence.Open)
            {
                Line(markdown, at, end, found);
            }

            at = end + 1;
        }

        return found;
    }

    /// <summary>
    /// The key a picture is kept and looked up by: its address, or for a <c>data:</c> address <c>data:sha256:</c> and the address's
    /// SHA-256, so that a long address is not written twice.
    /// </summary>
    public static string Key(string target)
    {
        ArgumentNullException.ThrowIfNull(target);
        return IsData(target) ? "data:" + Sha256Digest.Compute(Encoding.UTF8.GetBytes(target)) : target;
    }

    /// <summary>Whether <paramref name="target"/> is a <c>data:</c> address.</summary>
    public static bool IsData(string target) => target is not null && target.StartsWith("data:", StringComparison.OrdinalIgnoreCase);

    /// <summary>
    /// Whether <paramref name="target"/> is an address on the web or of any other scheme but <c>file:</c> and <c>data:</c>: never
    /// fetched, since a picture's address can carry data out.
    /// </summary>
    public static bool IsWeb(string target)
    {
        ArgumentNullException.ThrowIfNull(target);
        if (target.StartsWith("//", StringComparison.Ordinal) || target.StartsWith("www.", StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }

        int colon = target.IndexOf(':', StringComparison.Ordinal);

        // One letter before a colon is a drive, as in C:\; a scheme has two or more.
        return colon >= 2 && char.IsAsciiLetter(target[0]) && target.AsSpan(0, colon).ContainsAnyExcept(SchemeCharacters) is false
            && !IsData(target) && !target.StartsWith("file:", StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>
    /// What a <c>data:</c> address is read through: base64 and its header. Any other character ends it, so that reading one never
    /// runs over another picture's brackets, and a long address costs its own length once.
    /// </summary>
    public static readonly System.Buffers.SearchValues<char> DataCharacters =
        System.Buffers.SearchValues.Create("abcdefghijklmnopqrstuvwxyzABCDEFGHIJKLMNOPQRSTUVWXYZ0123456789+/=;,:._-%");

    private static readonly System.Buffers.SearchValues<char> SchemeCharacters =
        System.Buffers.SearchValues.Create("abcdefghijklmnopqrstuvwxyzABCDEFGHIJKLMNOPQRSTUVWXYZ0123456789+.-");

    /// <summary>The fence the lines read so far are in, if any.</summary>
    private sealed class Fence
    {
        private char _mark;
        private int _length;

        /// <summary>Whether a fence is open.</summary>
        public bool Open => _length > 0;

        /// <summary>Whether <paramref name="line"/> opens or closes a fence: up to three spaces, then three or more backticks or tildes.</summary>
        public bool Turns(ReadOnlySpan<char> line)
        {
            ReadOnlySpan<char> trimmed = line.TrimStart(' ');
            char mark = trimmed.Length > 0 ? trimmed[0] : '\0';
            if (line.Length - trimmed.Length > 3 || mark is not ('`' or '~'))
            {
                return false;
            }

            int length = 0;
            while (length < trimmed.Length && trimmed[length] == mark)
            {
                length++;
            }

            if (length < 3 || (Open && (mark != _mark || length < _length)))
            {
                return false;
            }

            if (Open)
            {
                _length = 0;
            }
            else
            {
                _mark = mark;
                _length = length;
            }

            return true;
        }
    }

    /// <summary>The pictures of one line outside a fence, code spans skipped.</summary>
    private static void Line(string text, int start, int end, List<(string, string)> found)
    {
        int at = start;
        while (at < end)
        {
            char c = text[at];
            if (c == '\\')
            {
                at += 2;
            }
            else if (c == '`')
            {
                at = SkipCode(text, at, end);
            }
            else if (c == '!' && at + 1 < end && text[at + 1] == '[' && Picture(text, at + 2, end, out string caption, out string target, out int next))
            {
                found.Add((caption, target));
                at = next;
            }
            else
            {
                at++;
            }
        }
    }

    /// <summary>Past a code span that opens at <paramref name="at"/>; past its opening backticks alone when none closes it on the line.</summary>
    private static int SkipCode(string text, int at, int end)
    {
        int run = at;
        while (run < end && text[run] == '`')
        {
            run++;
        }

        int length = run - at;
        for (int look = run; look < end; look++)
        {
            if (text[look] != '`')
            {
                continue;
            }

            int close = look;
            while (close < end && text[close] == '`')
            {
                close++;
            }

            if (close - look == length)
            {
                return close;
            }

            look = close;
        }

        return run;
    }

    /// <summary>A picture whose caption begins at <paramref name="at"/>: its caption, its address and where it ends.</summary>
    private static bool Picture(string text, int at, int end, out string caption, out string target, out int next)
    {
        caption = string.Empty;
        target = string.Empty;
        next = at;
        int depth = 0;
        int close = -1;
        for (int look = at; look < end && look - at <= MaxCaption; look++)
        {
            char c = text[look];
            if (c == '\\')
            {
                look++;
            }
            else if (c == '[')
            {
                depth++;
            }
            else if (c == ']' && depth-- == 0)
            {
                close = look;
                break;
            }
        }

        if (close < 0 || !Tail(text, close + 1, end, out target, out next))
        {
            return false;
        }

        caption = text[at..close];
        return true;
    }

    /// <summary>The address and title after a caption, as the desktop reads a link's: <c>(address "title")</c>.</summary>
    private static bool Tail(string text, int index, int end, out string target, out int next)
    {
        target = string.Empty;
        next = index;
        if (index >= end || text[index] != '(')
        {
            return false;
        }

        int at = Spaces(text, index + 1, end);
        bool data = string.Compare(text, at, "data:", 0, 5, StringComparison.OrdinalIgnoreCase) == 0;
        int limit = Math.Min(end, at + (data ? MaxDataScan : MaxAddress));
        if (at < limit && text[at] == '<')
        {
            int closing = text.IndexOf('>', at + 1, limit - at - 1);
            if (closing < 0 || text.AsSpan(at + 1, closing - at - 1).Contains('<'))
            {
                return false;
            }

            target = Unescape(text.AsSpan(at + 1, closing - at - 1));
            at = closing + 1;
        }
        else
        {
            int start = at;
            int depth = 0;
            while (at < limit && !char.IsWhiteSpace(text[at]) && !char.IsControl(text[at]) && (text[at] != ')' || depth > 0) && (!data || DataCharacters.Contains(text[at])))
            {
                depth += text[at] switch
                {
                    '(' => 1,
                    ')' => -1,
                    _ => 0,
                };
                at += text[at] == '\\' && at + 1 < limit ? 2 : 1;
            }

            if (depth != 0)
            {
                return false;
            }

            target = Unescape(text.AsSpan(start, Math.Min(at, limit) - start));
        }

        at = Spaces(text, at, end);
        if (at < end && text[at] is '"' or '\'' or '(')
        {
            char closing = text[at] == '(' ? ')' : text[at];
            int close = text.IndexOf(closing, at + 1, end - at - 1);
            if (close < 0)
            {
                return false;
            }

            at = Spaces(text, close + 1, end);
        }

        if (at >= end || text[at] != ')')
        {
            return false;
        }

        next = at + 1;
        return true;
    }

    private static int Spaces(string text, int at, int end)
    {
        while (at < end && text[at] is ' ' or '\t')
        {
            at++;
        }

        return at;
    }

    /// <summary>The text with each backslash before punctuation taken out, as the desktop's Markdown reader reads an escape.</summary>
    public static string Unescape(ReadOnlySpan<char> text)
    {
        if (!text.Contains('\\'))
        {
            return text.ToString();
        }

        var plain = new StringBuilder(text.Length);
        for (int at = 0; at < text.Length; at++)
        {
            if (text[at] == '\\' && at + 1 < text.Length && char.IsPunctuation(text[at + 1]))
            {
                at++;
            }

            plain.Append(text[at]);
        }

        return plain.ToString();
    }
}
