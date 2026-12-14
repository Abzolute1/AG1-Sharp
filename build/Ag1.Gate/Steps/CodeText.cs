using System.Text;

namespace Ag1.Gate.Steps;

/// <summary>
/// Just enough C# lexing for the source scan: it blanks comments and string and character literals (keeping
/// line breaks), so that braces and keywords inside them are not mistaken for code.
/// </summary>
internal static class CodeText
{
    /// <summary>Returns <paramref name="text"/> with every comment and literal replaced by spaces of the same shape.</summary>
    public static string BlankCommentsAndLiterals(string text)
    {
        var result = new StringBuilder(text.Length);
        int index = 0;
        while (index < text.Length)
        {
            int end = LiteralOrCommentEnd(text, index);
            if (end < 0)
            {
                result.Append(text[index]);
                index++;
                continue;
            }

            for (int position = index; position < end; position++)
            {
                result.Append(text[position] is '\n' or '\r' ? text[position] : ' ');
            }

            index = end;
        }

        return result.ToString();
    }

    /// <summary>The index of the brace that closes the one at <paramref name="open"/>, or -1.</summary>
    public static int MatchingBrace(string code, int open)
    {
        if (open < 0)
        {
            return -1;
        }

        int depth = 0;
        for (int index = open; index < code.Length; index++)
        {
            if (code[index] == '{')
            {
                depth++;
            }
            else if (code[index] == '}' && --depth == 0)
            {
                return index;
            }
        }

        return -1;
    }

    /// <summary>How many braces are open at <paramref name="index"/>.</summary>
    public static int BraceDepthAt(string code, int index)
    {
        int depth = 0;
        for (int position = 0; position < index; position++)
        {
            depth += code[position] switch
            {
                '{' => 1,
                '}' => -1,
                _ => 0,
            };
        }

        return depth;
    }

    /// <summary>The 1-based line of <paramref name="index"/>.</summary>
    public static int LineOf(string code, int index)
    {
        int line = 1;
        for (int position = 0; position < index; position++)
        {
            if (code[position] == '\n')
            {
                line++;
            }
        }

        return line;
    }

    /// <summary>If a comment or literal starts at <paramref name="index"/>, returns the index just past it; otherwise -1.</summary>
    private static int LiteralOrCommentEnd(string text, int index)
    {
        char current = text[index];
        char next = index + 1 < text.Length ? text[index + 1] : '\0';
        if (current == '/' && next == '/')
        {
            int newline = text.IndexOf('\n', index);
            return newline < 0 ? text.Length : newline;
        }

        if (current == '/' && next == '*')
        {
            int close = text.IndexOf("*/", index + 2, StringComparison.Ordinal);
            return close < 0 ? text.Length : close + 2;
        }

        if (current == '\'')
        {
            return QuotedEnd(text, index, '\'', verbatim: false);
        }

        // A string may be prefixed by any mix of $ and @; the prefix decides how it ends.
        int quote = index;
        bool verbatim = false;
        while (quote < text.Length && text[quote] is '$' or '@')
        {
            verbatim |= text[quote] == '@';
            quote++;
        }

        if (quote >= text.Length || text[quote] != '"')
        {
            return -1;
        }

        int quotes = 0;
        while (quote + quotes < text.Length && text[quote + quotes] == '"')
        {
            quotes++;
        }

        return quotes >= 3 ? RawStringEnd(text, quote, quotes) : QuotedEnd(text, quote, '"', verbatim);
    }

    private static int RawStringEnd(string text, int start, int quotes)
    {
        string delimiter = new('"', quotes);
        int close = text.IndexOf(delimiter, start + quotes, StringComparison.Ordinal);
        if (close < 0)
        {
            return text.Length;
        }

        // A longer run of quotes still closes at its last `quotes` characters.
        int end = close + quotes;
        while (end < text.Length && text[end] == '"')
        {
            end++;
        }

        return end;
    }

    private static int QuotedEnd(string text, int start, char quote, bool verbatim)
    {
        int index = start + 1;
        while (index < text.Length)
        {
            char c = text[index];
            if (verbatim && c == quote && index + 1 < text.Length && text[index + 1] == quote)
            {
                index += 2;
            }
            else if (!verbatim && c == '\\')
            {
                index += 2;
            }
            else if (c == quote || (!verbatim && c == '\n'))
            {
                return index + 1;
            }
            else
            {
                index++;
            }
        }

        return text.Length;
    }
}
