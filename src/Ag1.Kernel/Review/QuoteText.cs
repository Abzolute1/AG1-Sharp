using System.Text;

namespace Ag1.Kernel.Review;

/// <summary>
/// How a reviewer's quote is compared with the text it cites (2026-12-10): both sides with every run of white space made one space and
/// the Markdown emphasis characters, the backtick and the asterisk, taken out; then the quote must stand in the text exactly. Nothing
/// looser: a quote with a word changed, added or left out does not verify.
/// </summary>
internal static class QuoteText
{
    /// <summary>The fewest characters a requirement's quote has, once compared: fewer would stand somewhere in almost any text.</summary>
    public const int ShortestRequirement = 8;

    /// <summary><paramref name="text"/> as quotes are compared.</summary>
    public static string Normalize(string text)
    {
        ArgumentNullException.ThrowIfNull(text);
        var normal = new StringBuilder(text.Length);
        bool space = false;
        foreach (char c in text)
        {
            if (c is '`' or '*')
            {
                continue;
            }

            if (char.IsWhiteSpace(c))
            {
                space = normal.Length > 0;
                continue;
            }

            if (space)
            {
                normal.Append(' ');
                space = false;
            }

            normal.Append(c);
        }

        return normal.ToString();
    }

    /// <summary>Whether <paramref name="quote"/>, compared, stands in <paramref name="text"/>; an empty quote stands nowhere.</summary>
    public static bool Stands(string text, string quote)
    {
        string wanted = Normalize(quote);
        return wanted.Length > 0 && Normalize(text).Contains(wanted, StringComparison.Ordinal);
    }

    /// <summary>How many lines <paramref name="quote"/> spans as written.</summary>
    public static int Lines(string quote)
    {
        ArgumentNullException.ThrowIfNull(quote);
        return quote.Trim().Split('\n').Length;
    }

    /// <summary>A workspace path as a goal or a reviewer may write it, compared: forward slashes, no leading <c>./</c>.</summary>
    public static string Path(string path)
    {
        ArgumentNullException.ThrowIfNull(path);
        string forward = path.Trim().Replace('\\', '/');
        while (forward.StartsWith("./", StringComparison.Ordinal))
        {
            forward = forward[2..];
        }

        return forward;
    }
}
