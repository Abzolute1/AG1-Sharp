using System.Text;

namespace Ag1.Desktop.Presentation.Text;

/// <summary>
/// The addresses of a model's links: a link's <c>(address "title")</c> after its text, an <c>&lt;autolink&gt;</c>, and a bare
/// <c>https://</c> or <c>www.</c> address in the text. Each reads at most <see cref="InlineParser.MaxAddress"/> characters
/// ahead, so reading a block stays linear. An address is only text: nothing here opens it.
/// </summary>
internal static class InlineAddress
{
    private const string Trailing = "?!.,:;*_~'\"";

    /// <summary>A link's tail at <paramref name="index"/>, right after its <c>]</c>: <c>(address)</c> or <c>(address "title")</c>.</summary>
    public static bool TryLinkTail(string text, int index, out string target, out int end)
    {
        target = string.Empty;
        end = index;
        if (index >= text.Length || text[index] != '(')
        {
            return false;
        }

        int limit = Math.Min(text.Length, index + InlineParser.MaxAddress);
        int at = Spaces(text, index + 1, limit);

        // A picture's data address (images out of 2026-12-05) is read further, through base64 and its header alone, so that it is read
        // in its own length and never over another bracket.
        bool data = string.Compare(text, at, "data:", 0, 5, StringComparison.OrdinalIgnoreCase) == 0;
        limit = data ? Math.Min(text.Length, at + Ag1.Contracts.Model.AnswerPictures.MaxDataScan) : limit;
        // A valid tail must end in a closing parenthesis inside this bound. Avoid
        // walking thousands of characters per unfinished link in streaming Markdown.
        if (at >= limit || (!data && !text.AsSpan(at, limit - at).Contains(')')))
        {
            return false;
        }

        if (text[at] == '<')
        {
            int close = text.IndexOf('>', at + 1, limit - at - 1);
            if (close < 0 || text.AsSpan(at + 1, close - at - 1).IndexOfAny('\n', '<') >= 0)
            {
                return false;
            }

            target = Unescape(text.AsSpan(at + 1, close - at - 1));
            at = close + 1;
        }
        else
        {
            int start = at;
            int depth = 0;
            while (at < limit && !char.IsWhiteSpace(text[at]) && !char.IsControl(text[at]) && (text[at] != ')' || depth > 0) && (!data || Ag1.Contracts.Model.AnswerPictures.DataCharacters.Contains(text[at])))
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

        at = Spaces(text, at, limit);
        if (at < limit && text[at] is '"' or '\'' or '(')
        {
            char closing = text[at] == '(' ? ')' : text[at];
            int close = text.IndexOf(closing, at + 1, limit - at - 1);
            if (close < 0)
            {
                return false;
            }

            at = Spaces(text, close + 1, limit);
        }

        if (at >= limit || text[at] != ')')
        {
            return false;
        }

        end = at + 1;
        return true;
    }

    /// <summary>An autolink at <paramref name="index"/>: <c>&lt;scheme:…&gt;</c> or <c>&lt;name@host&gt;</c>.</summary>
    public static bool TryAngle(string text, int index, out string address, out string target, out int end)
    {
        address = string.Empty;
        target = string.Empty;
        end = index;
        int limit = Math.Min(text.Length, index + 1 + InlineParser.MaxAddress);
        int at = index + 1;
        while (at < limit && text[at] != '>')
        {
            if (char.IsWhiteSpace(text[at]) || text[at] == '<')
            {
                return false;
            }

            at++;
        }

        if (at >= limit)
        {
            return false;
        }

        address = text[(index + 1)..at];
        int colon = address.IndexOf(':', StringComparison.Ordinal);
        bool scheme = colon is >= 2 and <= 32 && char.IsAsciiLetter(address[0]) && address.AsSpan(0, colon).ContainsAnyExcept(SchemeCharacters) is false;
        bool mail = !scheme && address.IndexOf('@', StringComparison.Ordinal) is > 0 && address[^1] != '@';
        if (!scheme && !mail)
        {
            return false;
        }

        target = mail ? "mailto:" + address : address;
        end = at + 1;
        return true;
    }

    /// <summary>A bare address at <paramref name="index"/> at the start of a word: <c>https://…</c>, <c>http://…</c> or <c>www.…</c>.</summary>
    public static bool TryBare(string text, int index, out string target, out int end)
    {
        target = string.Empty;
        end = index;
        if (index > 0 && !char.IsWhiteSpace(text[index - 1]) && text[index - 1] is not ('(' or '*' or '_' or '~' or '"' or '\''))
        {
            return false;
        }

        ReadOnlySpan<char> rest = text.AsSpan(index);
        int scheme = rest.StartsWith("https://", StringComparison.OrdinalIgnoreCase) ? 8
            : rest.StartsWith("http://", StringComparison.OrdinalIgnoreCase) ? 7
            : rest.StartsWith("www.", StringComparison.OrdinalIgnoreCase) ? 4
            : 0;
        if (scheme == 0)
        {
            return false;
        }

        int at = index + scheme;
        int opened = 0;
        int closed = 0;
        while (at < text.Length && !char.IsWhiteSpace(text[at]) && text[at] != '<')
        {
            opened += text[at] == '(' ? 1 : 0;
            closed += text[at] == ')' ? 1 : 0;
            at++;
        }

        while (at > index + scheme)
        {
            char last = text[at - 1];
            if (Trailing.Contains(last, StringComparison.Ordinal))
            {
                at--;
            }
            else if (last == ')' && closed > opened)
            {
                closed--;
                at--;
            }
            else
            {
                break;
            }
        }

        if (at <= index + scheme || !char.IsLetterOrDigit(text[index + scheme]))
        {
            return false;
        }

        string written = text[index..at];
        target = scheme == 4 ? "https://" + written : written;
        end = at;
        return true;
    }

    private static readonly System.Buffers.SearchValues<char> SchemeCharacters = System.Buffers.SearchValues.Create("abcdefghijklmnopqrstuvwxyzABCDEFGHIJKLMNOPQRSTUVWXYZ0123456789+.-");

    private static int Spaces(string text, int at, int limit)
    {
        while (at < limit && text[at] is ' ' or '\t' or '\n')
        {
            at++;
        }

        return at;
    }

    private static string Unescape(ReadOnlySpan<char> address)
    {
        if (!address.Contains('\\'))
        {
            return address.ToString();
        }

        var plain = new StringBuilder(address.Length);
        for (int index = 0; index < address.Length; index++)
        {
            if (address[index] == '\\' && index + 1 < address.Length && char.IsPunctuation(address[index + 1]))
            {
                index++;
            }

            plain.Append(address[index]);
        }

        return plain.ToString();
    }
}
