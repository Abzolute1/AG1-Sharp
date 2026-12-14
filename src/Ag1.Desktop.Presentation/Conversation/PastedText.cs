using System.Globalization;
using System.Text;

namespace Ag1.Desktop.Presentation.Conversation;

/// <summary>
/// A long paste as a document on the message (the owner, 2026-12-05: "A user input filled with several hudnred lines is bad habit"; row
/// D-P8-120). Text pasted into the composer that is longer than <see cref="MostLines"/> lines or <see cref="MostChars"/> characters is
/// not typed into the input: it joins the attached row as "Pasted text", "Pasted text 2", …, with its size. It goes to the model as the
/// owner's own words, inside the message after the typed words, each separated by a blank line (<see cref="Message"/>), in a plain chat,
/// a plan and a goal alike; an attached file goes as a <c>read</c> result marked as untrusted data, which a paste of the owner's is not.
/// The transcript folds it back behind a quiet row (<see cref="Fold"/>) while the desktop still keeps it (<see cref="PastedTexts"/>).
/// </summary>
public static class PastedText
{
    /// <summary>The most lines a paste typed into the input may have; one longer becomes a document.</summary>
    public const int MostLines = 20;

    /// <summary>The most characters a paste typed into the input may have; one longer becomes a document.</summary>
    public const int MostChars = 2_000;

    /// <summary>The name of the first paste on a message; the next are "Pasted text 2", "Pasted text 3", ….</summary>
    public const string Name = "Pasted text";

    private const string Separator = "\n\n";
    private const string GoalLead = "Goal: ";

    /// <summary>Whether <paramref name="text"/> becomes a document rather than words in the input.</summary>
    public static bool IsLong(string text)
    {
        ArgumentNullException.ThrowIfNull(text);
        string kept = Normalize(text);
        return kept.Length > MostChars || Lines(kept) > MostLines;
    }

    /// <summary>
    /// The paste as it is kept and sent: line feeds for every line break, no blank lines before its first line and no white space after its
    /// last; the first line keeps its indent.
    /// </summary>
    public static string Normalize(string text)
    {
        ArgumentNullException.ThrowIfNull(text);
        string lines = text.ReplaceLineEndings("\n").TrimEnd();
        int start = 0;
        for (int at = 0; at < lines.Length && char.IsWhiteSpace(lines[at]); at++)
        {
            start = lines[at] == '\n' ? at + 1 : start;
        }

        return lines[start..];
    }

    /// <summary>The lines of <paramref name="text"/>: one more than its line feeds, none for no text.</summary>
    public static int Lines(string text)
    {
        ArgumentNullException.ThrowIfNull(text);
        return text.Length == 0 ? 0 : text.Count(static c => c == '\n') + 1;
    }

    /// <summary>Its size in the quiet type: "240 lines", or for one long line "12,400 characters".</summary>
    public static string Size(string text)
    {
        int lines = Lines(text);
        return lines > 1
            ? lines.ToString("N0", CultureInfo.CurrentCulture) + " lines"
            : text.Length.ToString("N0", CultureInfo.CurrentCulture) + (text.Length == 1 ? " character" : " characters");
    }

    /// <summary>The name of the <paramref name="number"/>th paste on a message, counted from 1.</summary>
    public static string Named(int number) => number <= 1 ? Name : Name + " " + number.ToString(CultureInfo.InvariantCulture);

    /// <summary>
    /// The message as it is sent: the typed words, then each paste, each after a blank line; with no typed words, the pastes alone. This is
    /// the text of a plain message, and the objective of a plan or a goal.
    /// </summary>
    public static string Message(string typed, IEnumerable<string> pasted)
    {
        ArgumentNullException.ThrowIfNull(typed);
        ArgumentNullException.ThrowIfNull(pasted);
        var text = new StringBuilder(typed.Trim());
        foreach (string piece in pasted)
        {
            if (text.Length > 0)
            {
                text.Append(Separator);
            }

            text.Append(piece);
        }

        return text.ToString();
    }

    /// <summary>
    /// The owner's message as the transcript shows it: <paramref name="message"/> without the pastes of <paramref name="known"/> it carries,
    /// and those pastes in order, each behind a quiet row. A paste is found where the composer put it: at the start of the message (or of a
    /// goal's statement) or after a blank line, and ending the message or a line. Nothing else of the message is changed.
    /// </summary>
    public static (string Message, IReadOnlyList<PastedPiece> Pasted) Fold(string message, IReadOnlyCollection<string> known)
    {
        ArgumentNullException.ThrowIfNull(message);
        ArgumentNullException.ThrowIfNull(known);
        if (known.Count == 0 || message.Length == 0)
        {
            return (message, []);
        }

        var spans = new List<(int Start, int End, int CutFrom, string Text)>();
        foreach (string piece in known.Where(static piece => piece.Length > 0).OrderByDescending(static piece => piece.Length))
        {
            Find(message, piece, spans);
            if (piece.TrimStart() is { Length: > 0 } trimmed && trimmed.Length < piece.Length)
            {
                Find(message, trimmed, spans);
            }
        }

        if (spans.Count == 0)
        {
            return (message, []);
        }

        spans.Sort(static (one, other) => one.Start.CompareTo(other.Start));
        var shown = new StringBuilder(message.Length);
        var pasted = new List<PastedPiece>(spans.Count);
        int at = 0;
        foreach ((int start, int end, int cutFrom, string text) in spans)
        {
            shown.Append(message, at, cutFrom - at);
            pasted.Add(new PastedPiece(Named(pasted.Count + 1), text));
            at = end;
        }

        shown.Append(message, at, message.Length - at);
        return (shown.ToString().Trim(), pasted);
    }

    /// <summary>Adds each place <paramref name="piece"/> stands in <paramref name="message"/> as the composer put it, apart from those found.</summary>
    private static void Find(string message, string piece, List<(int Start, int End, int CutFrom, string Text)> spans)
    {
        for (int start = message.IndexOf(piece, StringComparison.Ordinal); start >= 0; start = message.IndexOf(piece, start + 1, StringComparison.Ordinal))
        {
            int end = start + piece.Length;
            bool after = end == message.Length || message[end] == '\n' || message[end] == '\r';
            bool first = start == 0 || (start == GoalLead.Length && message.StartsWith(GoalLead, StringComparison.Ordinal));
            bool blank = start >= Separator.Length && string.CompareOrdinal(message, start - Separator.Length, Separator, 0, Separator.Length) == 0;
            if (!after || !(first || blank) || spans.Exists(span => start < span.End && end > span.Start))
            {
                continue;
            }

            spans.Add((start, end, blank ? start - Separator.Length : start, piece));
        }
    }
}
