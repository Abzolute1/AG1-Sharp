using System.Net;

namespace Ag1.ToolHost.Tools.Web;

/// <summary>
/// A tolerant HTML tokenizer of the tool host's own (plan revision 76, design notes C21), for pages
/// from the web: bounded in what it reads and makes, never failing on malformed input, and never running anything.
/// Comments, doctypes and processing instructions are skipped. The content of <c>script</c>, <c>style</c>,
/// <c>textarea</c> and <c>title</c> is raw text up to its closing tag, so markup inside a script is never taken for tags.
/// </summary>
internal static class HtmlTokenizer
{
    /// <summary>The most characters of a document that are read; the rest is left out.</summary>
    public const int MaxChars = 2_000_000;

    /// <summary>The most tokens made; the rest of the document is left out.</summary>
    public const int MaxTokens = 400_000;

    /// <summary>The most attributes kept on one tag.</summary>
    public const int MaxAttributes = 64;

    private static readonly string[] RawTextElements = ["script", "style", "textarea", "title", "xmp", "noscript"];

    public static List<HtmlToken> Tokenize(string html)
    {
        ArgumentNullException.ThrowIfNull(html);
        string source = html.Length <= MaxChars ? html : html[..MaxChars];
        var tokens = new List<HtmlToken>();
        int at = 0;
        while (at < source.Length && tokens.Count < MaxTokens)
        {
            int open = source.IndexOf('<', at);
            if (open < 0)
            {
                AddText(tokens, source, at, source.Length);
                break;
            }

            AddText(tokens, source, at, open);
            at = ReadMarkup(tokens, source, open);
        }

        return tokens;
    }

    /// <summary>Reads the markup that starts at <paramref name="open"/> and returns where reading goes on.</summary>
    private static int ReadMarkup(List<HtmlToken> tokens, string source, int open)
    {
        if (string.CompareOrdinal(source, open, "<!--", 0, 4) == 0)
        {
            int close = source.IndexOf("-->", open + 4, StringComparison.Ordinal);
            return close < 0 ? source.Length : close + 3;
        }

        char next = open + 1 < source.Length ? source[open + 1] : '\0';
        if (next is '!' or '?')
        {
            int close = source.IndexOf('>', open + 2);
            return close < 0 ? source.Length : close + 1;
        }

        bool closing = next == '/';
        int nameStart = open + (closing ? 2 : 1);
        int nameEnd = nameStart;
        while (nameEnd < source.Length && IsNameChar(source[nameEnd]))
        {
            nameEnd++;
        }

        if (nameEnd == nameStart || !char.IsAsciiLetter(source[nameStart]))
        {
            // A '<' that opens no tag is text.
            tokens.Add(HtmlToken.TextOf("<"));
            return open + 1;
        }

        string name = source[nameStart..nameEnd].ToLowerInvariant();
        (Dictionary<string, string> attributes, bool selfClosing, int after) = ReadAttributes(source, nameEnd);
        if (closing)
        {
            tokens.Add(new HtmlToken(HtmlTokenKind.End, name, string.Empty, new Dictionary<string, string>(StringComparer.Ordinal), SelfClosing: false));
            return after;
        }

        tokens.Add(new HtmlToken(HtmlTokenKind.Start, name, string.Empty, attributes, selfClosing));
        if (selfClosing || Array.IndexOf(RawTextElements, name) < 0)
        {
            return after;
        }

        int end = IndexOfClosing(source, name, after);
        if (end > after)
        {
            tokens.Add(HtmlToken.TextOf(name is "textarea" or "title" ? WebUtility.HtmlDecode(source[after..end]) : source[after..end]));
        }

        if (end >= source.Length)
        {
            return source.Length;
        }

        tokens.Add(new HtmlToken(HtmlTokenKind.End, name, string.Empty, new Dictionary<string, string>(StringComparer.Ordinal), SelfClosing: false));
        int closeEnd = source.IndexOf('>', end);
        return closeEnd < 0 ? source.Length : closeEnd + 1;
    }

    private static (Dictionary<string, string> Attributes, bool SelfClosing, int After) ReadAttributes(string source, int at)
    {
        var attributes = new Dictionary<string, string>(StringComparer.Ordinal);
        bool selfClosing = false;
        while (at < source.Length)
        {
            char c = source[at];
            if (c == '>')
            {
                return (attributes, selfClosing, at + 1);
            }

            if (char.IsWhiteSpace(c))
            {
                at++;
                continue;
            }

            if (c == '/')
            {
                selfClosing = at + 1 < source.Length && source[at + 1] == '>';
                at++;
                continue;
            }

            int nameStart = at;
            while (at < source.Length && !char.IsWhiteSpace(source[at]) && source[at] is not ('=' or '>' or '/'))
            {
                at++;
            }

            string name = source[nameStart..at].ToLowerInvariant();
            while (at < source.Length && char.IsWhiteSpace(source[at]))
            {
                at++;
            }

            string value = string.Empty;
            if (at < source.Length && source[at] == '=')
            {
                at++;
                while (at < source.Length && char.IsWhiteSpace(source[at]))
                {
                    at++;
                }

                if (at < source.Length && source[at] is '"' or '\'')
                {
                    char quote = source[at];
                    int close = source.IndexOf(quote, at + 1);
                    int end = close < 0 ? source.Length : close;
                    value = source[(at + 1)..end];
                    at = close < 0 ? source.Length : close + 1;
                }
                else
                {
                    int valueStart = at;
                    while (at < source.Length && !char.IsWhiteSpace(source[at]) && source[at] != '>')
                    {
                        at++;
                    }

                    value = source[valueStart..at];
                }
            }

            if (name.Length > 0 && attributes.Count < MaxAttributes)
            {
                attributes.TryAdd(name, WebUtility.HtmlDecode(value));
            }
        }

        return (attributes, selfClosing, source.Length);
    }

    /// <summary>Where <c>&lt;/name</c> starts after <paramref name="from"/>, case aside; the end of the source when it never does.</summary>
    private static int IndexOfClosing(string source, string name, int from)
    {
        int at = from;
        while (at < source.Length)
        {
            int open = source.IndexOf("</", at, StringComparison.Ordinal);
            if (open < 0)
            {
                return source.Length;
            }

            int nameEnd = open + 2 + name.Length;
            if (nameEnd <= source.Length
                && string.Compare(source, open + 2, name, 0, name.Length, StringComparison.OrdinalIgnoreCase) == 0
                && (nameEnd == source.Length || !IsNameChar(source[nameEnd])))
            {
                return open;
            }

            at = open + 2;
        }

        return source.Length;
    }

    private static void AddText(List<HtmlToken> tokens, string source, int from, int to)
    {
        if (to > from)
        {
            tokens.Add(HtmlToken.TextOf(WebUtility.HtmlDecode(source[from..to])));
        }
    }

    private static bool IsNameChar(char c) => char.IsAsciiLetterOrDigit(c) || c is '-' or '_' or ':';
}
