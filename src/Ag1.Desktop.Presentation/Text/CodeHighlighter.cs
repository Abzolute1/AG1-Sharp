namespace Ag1.Desktop.Presentation.Text;

/// <summary>
/// Splits code into tokens for v11's greyscale highlighting (stage B): keywords, strings, comments, numbers and punctuation of
/// the common languages, line by line. A comment or a string that runs over lines is carried in a small state from one line to
/// the next, so a view that receives code as it streams tokenises only the lines that are new. A language it does not know is
/// one plain token per line.
/// </summary>
public sealed class CodeHighlighter
{
    private const int InComment = 1_000;
    private const int InString = 2_000;

    private readonly CodeLanguage _language;

    private CodeHighlighter(CodeLanguage language)
    {
        _language = language;
    }

    /// <summary>Whether the language is unknown, so that every line is plain.</summary>
    public bool IsPlain => _language.IsPlain;

    /// <summary>The highlighter for the language a fence names.</summary>
    public static CodeHighlighter For(string language) => new(CodeLanguage.Of(language));

    /// <summary>
    /// The tokens of <paramref name="line"/>, which together cover it. <paramref name="state"/> is what the line before left
    /// open (zero at the start of the code), and becomes what this line leaves open.
    /// </summary>
    public IReadOnlyList<CodeToken> Line(string line, ref int state)
    {
        ArgumentNullException.ThrowIfNull(line);
        var tokens = new List<CodeToken>();
        if (line.Length == 0)
        {
            return tokens;
        }

        if (_language.IsPlain)
        {
            tokens.Add(new CodeToken(0, line.Length, CodeTokenKind.Plain));
            return tokens;
        }

        int at = Carried(line, ref state, tokens);
        bool tagName = false;
        while (at < line.Length)
        {
            at = Next(line, at, ref state, ref tagName, tokens);
        }

        return tokens;
    }

    /// <summary>Ends what the line before left open, and returns where the rest of the line starts.</summary>
    private int Carried(string line, ref int state, List<CodeToken> tokens)
    {
        if (state < InComment)
        {
            return 0;
        }

        (string close, CodeTokenKind kind) = state >= InString
            ? (_language.LongQuotes[state - InString], CodeTokenKind.Quoted)
            : (_language.BlockComments[state - InComment].Close, CodeTokenKind.Comment);
        int end = line.IndexOf(close, StringComparison.Ordinal);
        if (end < 0)
        {
            Add(tokens, 0, line.Length, kind);
            return line.Length;
        }

        state = 0;
        Add(tokens, 0, end + close.Length, kind);
        return end + close.Length;
    }

    /// <summary>A comment or a long string that opens at <paramref name="at"/>; -1 when none does.</summary>
    private int Opened(string line, int at, ref int state, List<CodeToken> tokens)
    {
        foreach (string comment in _language.LineComments)
        {
            if (string.CompareOrdinal(line, at, comment, 0, comment.Length) == 0)
            {
                Add(tokens, at, line.Length - at, CodeTokenKind.Comment);
                return line.Length;
            }
        }

        for (int index = 0; index < _language.BlockComments.Count; index++)
        {
            (string open, string close) = _language.BlockComments[index];
            if (string.CompareOrdinal(line, at, open, 0, open.Length) == 0)
            {
                return Spanning(line, at, open.Length, close, InComment + index, CodeTokenKind.Comment, ref state, tokens);
            }
        }

        for (int index = 0; index < _language.LongQuotes.Count; index++)
        {
            string quote = _language.LongQuotes[index];
            if (string.CompareOrdinal(line, at, quote, 0, quote.Length) == 0)
            {
                return Spanning(line, at, quote.Length, quote, InString + index, CodeTokenKind.Quoted, ref state, tokens);
            }
        }

        return -1;
    }

    private int Next(string line, int at, ref int state, ref bool tagName, List<CodeToken> tokens)
    {
        char c = line[at];
        int opened = Opened(line, at, ref state, tokens);
        if (opened >= 0)
        {
            return opened;
        }

        if (_language.Quotes.Contains(c, StringComparison.Ordinal))
        {
            int end = at + 1;
            while (end < line.Length && line[end] != c)
            {
                end += line[end] == '\\' ? 2 : 1;
            }

            end = Math.Min(end + 1, line.Length);
            Add(tokens, at, end - at, CodeTokenKind.Quoted);
            return end;
        }

        if (char.IsAsciiDigit(c) && (at == 0 || !IsWord(line[at - 1])))
        {
            int end = at;
            while (end < line.Length && (char.IsAsciiLetterOrDigit(line[end]) || line[end] is '_' or '.'))
            {
                end++;
            }

            Add(tokens, at, end - at, CodeTokenKind.Number);
            return end;
        }

        if (char.IsLetter(c) || c is '_' or '$' or '@')
        {
            int end = at + 1;
            while (end < line.Length && (IsWord(line[end]) || (_language.DashedWords && line[end] == '-' && end + 1 < line.Length && IsWord(line[end + 1]))))
            {
                end++;
            }

            string word = line[at..end];
            CodeTokenKind kind = (_language.IsMarkup && tagName) || _language.Keywords.Contains(word) ? CodeTokenKind.Keyword : CodeTokenKind.Plain;
            tagName = false;
            Add(tokens, at, end - at, kind);
            return end;
        }

        if (char.IsWhiteSpace(c))
        {
            int end = at;
            while (end < line.Length && char.IsWhiteSpace(line[end]))
            {
                end++;
            }

            Add(tokens, at, end - at, CodeTokenKind.Plain);
            return end;
        }

        tagName = _language.IsMarkup && (c == '<' || (c == '/' && at > 0 && line[at - 1] == '<'));
        Add(tokens, at, 1, CodeTokenKind.Punctuation);
        return at + 1;
    }

    /// <summary>A comment or a string from its opening to its closing, or to the line's end with the state left open.</summary>
    private static int Spanning(string line, int at, int opening, string close, int open, CodeTokenKind kind, ref int state, List<CodeToken> tokens)
    {
        int end = line.IndexOf(close, at + opening, StringComparison.Ordinal);
        if (end < 0)
        {
            state = open;
            Add(tokens, at, line.Length - at, kind);
            return line.Length;
        }

        Add(tokens, at, end + close.Length - at, kind);
        return end + close.Length;
    }

    private static bool IsWord(char c) => char.IsLetterOrDigit(c) || c is '_' or '$';

    /// <summary>Adds a token, joined to the one before when they are of one kind.</summary>
    private static void Add(List<CodeToken> tokens, int start, int length, CodeTokenKind kind)
    {
        if (tokens.Count > 0 && tokens[^1].Kind == kind && tokens[^1].Start + tokens[^1].Length == start)
        {
            tokens[^1] = tokens[^1] with { Length = tokens[^1].Length + length };
            return;
        }

        tokens.Add(new CodeToken(start, length, kind));
    }
}
