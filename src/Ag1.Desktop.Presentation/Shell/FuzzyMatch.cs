namespace Ag1.Desktop.Presentation.Shell;

/// <summary>
/// The palette's matching (v11, stage C): a query matches a text when each of its words is found in the text in order, letter by
/// letter, ignoring case, starting where a word of the text starts (or found whole). A match ranks higher when it starts words, runs on without gaps, and starts early; a text that starts
/// with the query ranks highest. Nothing else is guessed: a query that is not in the text in order does not match.
/// </summary>
public static class FuzzyMatch
{
    private const int WordStart = 12;
    private const int Run = 8;
    private const int Letter = 2;
    private const int Prefix = 40;
    private const int Whole = 30;

    /// <summary>
    /// How well <paramref name="query"/> matches <paramref name="text"/>: 0 for an empty query, a positive score for a match, and
    /// null for none.
    /// </summary>
    public static int? Score(string query, string text)
    {
        ArgumentNullException.ThrowIfNull(query);
        ArgumentNullException.ThrowIfNull(text);
        string[] words = query.Split(' ', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        if (words.Length == 0)
        {
            return 0;
        }

        int total = 0;
        int from = 0;
        foreach (string word in words)
        {
            if (Word(word, text, from) is not { } found)
            {
                return null;
            }

            total += found.Score;
            from = found.End;
        }

        string trimmed = query.Trim();
        if (text.StartsWith(trimmed, StringComparison.OrdinalIgnoreCase))
        {
            total += Prefix + (text.Length == trimmed.Length ? Whole : 0);
        }

        // Of two equal matches, the shorter text is the closer one.
        return Math.Max(1, total - Math.Min(text.Length / 8, 10));
    }

    /// <summary>The best placement of one query word in <paramref name="text"/> from <paramref name="from"/> on, and where it ends.</summary>
    private static (int Score, int End)? Word(string word, string text, int from)
    {
        (int Score, int End)? best = null;

        // Each place the word's first letter occurs is tried, so that "ses" finds "session" after "use". A word starts where a
        // word of the text starts, or is found whole inside one: "theme" does not find t-h-e-m-e scattered through "Switch model".
        for (int start = from; start < text.Length; start++)
        {
            if (char.ToUpperInvariant(text[start]) != char.ToUpperInvariant(word[0])
                || !(IsWordStart(text, start) || text.AsSpan(start).StartsWith(word, StringComparison.OrdinalIgnoreCase)))
            {
                continue;
            }

            if (Placed(word, text, start) is { } placed && (best is null || placed.Score > best.Value.Score))
            {
                best = placed;
            }
        }

        return best;
    }

    /// <summary>The word's letters placed greedily from <paramref name="start"/>, scored; null when they do not all fit.</summary>
    private static (int Score, int End)? Placed(string word, string text, int start)
    {
        int score = 0;
        int at = start;
        int previous = -2;
        foreach (char letter in word)
        {
            while (at < text.Length && char.ToUpperInvariant(text[at]) != char.ToUpperInvariant(letter))
            {
                at++;
            }

            if (at >= text.Length)
            {
                return null;
            }

            score += Letter;
            if (IsWordStart(text, at))
            {
                score += WordStart;
            }

            if (at == previous + 1)
            {
                score += Run;
            }

            previous = at;
            at++;
        }

        // A match that starts later reads as a weaker one.
        return (score - Math.Min(start, 20) / 2, at);
    }

    private static bool IsWordStart(string text, int at) =>
        at == 0
        || !char.IsLetterOrDigit(text[at - 1])
        || (char.IsUpper(text[at]) && char.IsLower(text[at - 1]));
}
