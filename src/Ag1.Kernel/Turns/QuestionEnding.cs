namespace Ag1.Kernel.Turns;

/// <summary>
/// Whether an answer ends by asking the owner something, and the end of it a request for replies is given (the decision card of
/// 2026-12-10). Only the answer's last characters are read: a question mark, in any of the scripts that write one, after which nothing but
/// space, closing quotes, brackets or emphasis marks follows. An answer that ends in code, a list or a statement asks nothing.
/// </summary>
internal static class QuestionEnding
{
    /// <summary>How much of the end of an answer a request for replies is given, in UTF-16 units.</summary>
    public const int TailChars = 1_500;

    private static readonly char[] Questions = ['?', '？', '؟', ';', '⸮'];

    private static readonly char[] Closers = ['*', '_', ')', ']', '"', '\'', '”', '’', '»', '」', '』', '）'];

    /// <summary>Whether <paramref name="answer"/>'s last paragraph ends in a question.</summary>
    public static bool Asks(string? answer)
    {
        if (string.IsNullOrWhiteSpace(answer))
        {
            return false;
        }

        int end = answer.Length - 1;
        while (end >= 0 && (char.IsWhiteSpace(answer[end]) || Array.IndexOf(Closers, answer[end]) >= 0))
        {
            end--;
        }

        return end >= 0 && Array.IndexOf(Questions, answer[end]) >= 0;
    }

    /// <summary>
    /// The last <see cref="TailChars"/> or fewer characters of <paramref name="answer"/>, trimmed, starting after a space when it was cut so
    /// that no word is broken, and never between the halves of a surrogate pair.
    /// </summary>
    public static string Tail(string answer)
    {
        ArgumentNullException.ThrowIfNull(answer);
        string text = answer.Trim();
        if (text.Length <= TailChars)
        {
            return text;
        }

        int start = text.Length - TailChars;
        if (char.IsLowSurrogate(text[start]))
        {
            start++;
        }

        int space = text.IndexOfAny([' ', '\n', '\t'], start);
        return (space > 0 && space - start < 80 ? text[(space + 1)..] : text[start..]).TrimStart();
    }
}
