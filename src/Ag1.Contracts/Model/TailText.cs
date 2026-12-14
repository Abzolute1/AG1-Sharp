using System.Text;

namespace Ag1.Contracts.Model;

/// <summary>
/// How a harness state is written on the Anthropic wire when it stands where it was sent (audit 2026-12-02, V1): the first state of a
/// user's turn whole; each later one of the same turn with only the sections that changed since the one before, since the earlier
/// ones stay in view. The text is a function of the two states alone, so a state is written the same way in the request that sent it
/// live and in every later request that shows it again. A state whose shape is not a run of sections is written whole.
/// </summary>
public static class TailText
{
    /// <summary>The line a later state of a turn begins with.</summary>
    public const string ChangedHeader = "[harness state: only the sections that changed since the last harness state are shown; every other section is as it was then]";

    /// <summary>
    /// How far back, in units of <see cref="SentUnits"/>, the last whole state may stand before a state to a server on the owner's machine is
    /// written whole again: 96,000 units, 32,000 estimated tokens (reviews of 2026-12-11). Written as what changed, a section that has not
    /// changed stands only where it last did; without a bound the goal and the mode stood up to 60,300 estimated tokens back on the
    /// prompt-prefix bench. Every whole state stays in every later prompt and costs the history about 1,600 estimated tokens: at 16,000 the
    /// whole states took a third of the states kept at a window of 131,072 tokens, at 32,000 a quarter, and the first state a request shows
    /// is whole in any case, so a working history of about 40,000 tokens holds one or two.
    /// </summary>
    public const int LocalWholeAfter = 96_000;

    /// <summary>The whole text of a later state of a turn in which nothing changed.</summary>
    public const string Unchanged = "[harness state: unchanged since the last harness state]";

    /// <summary>The line a later state begins with on a wire that keeps every state where it was sent (<see cref="InPlace"/>).</summary>
    public const string ChangedLinesHeader = "[harness state: changes since the last one; + new line, - gone line]";

    /// <summary>
    /// The text of <paramref name="current"/> after <paramref name="previous"/> on a wire that keeps every state where it was sent (review of
    /// 2026-12-11): as <see cref="Of"/>, but a changed section is written as its lines added and its lines gone when that is shorter than
    /// the section whole. The list of files read, the list of items and the tasks change a line at a time and are long, and every state
    /// kept stays in every later prompt; written whole they took a quarter of the history on the prompt-prefix bench. Whole when there is
    /// no <paramref name="previous"/>.
    /// </summary>
    public static string Lines(string current, string? previous)
    {
        ArgumentNullException.ThrowIfNull(current);
        if (previous is null || Sections(current) is not { } now || Sections(previous) is not { } before)
        {
            return current;
        }

        var text = new StringBuilder(ChangedLinesHeader);
        bool changed = false;
        foreach ((string name, string block) in now)
        {
            string? earlier = before.Find(section => string.Equals(section.Name, name, StringComparison.Ordinal)).Block;
            if (string.Equals(earlier, block, StringComparison.Ordinal))
            {
                continue;
            }

            string written = earlier is null ? block : Difference(name, Body(earlier), Body(block)) is { } difference && difference.Length < block.Length ? difference : block;
            text.Append('\n').Append(written);
            changed = true;
        }

        foreach ((string name, _) in before.Where(earlier => !now.Exists(section => string.Equals(section.Name, earlier.Name, StringComparison.Ordinal))))
        {
            text.Append('\n').Append('<').Append(name).Append(">\n</").Append(name).Append('>');
            changed = true;
        }

        return changed ? text.ToString() : Unchanged;
    }

    /// <summary>The lines of a section's block between its tags.</summary>
    private static string[] Body(string block)
    {
        string[] lines = block.Split('\n');
        return lines[1..^1];
    }

    /// <summary>
    /// A section as the lines added to it (<c>+ </c>) and the lines gone from it (<c>- </c>), each counted as often as it stands: a line
    /// moved within the section is neither. Null when the two hold the same lines in another order, which only the whole section shows.
    /// </summary>
    private static string? Difference(string name, string[] before, string[] now)
    {
        var left = new Dictionary<string, int>(StringComparer.Ordinal);
        foreach (string line in before)
        {
            left[line] = left.GetValueOrDefault(line) + 1;
        }

        var added = new List<string>();
        foreach (string line in now)
        {
            if (left.GetValueOrDefault(line) > 0)
            {
                left[line]--;
            }
            else
            {
                added.Add(line);
            }
        }

        var gone = new List<string>();
        foreach (string line in before)
        {
            if (left.GetValueOrDefault(line) > 0)
            {
                left[line]--;
                gone.Add(line);
            }
        }

        if (added.Count == 0 && gone.Count == 0)
        {
            return null;
        }

        var text = new StringBuilder().Append('<').Append(name).Append(" changed>");
        foreach (string line in added)
        {
            text.Append("\n+ ").Append(line);
        }

        foreach (string line in gone)
        {
            text.Append("\n- ").Append(line);
        }

        return text.Append("\n</").Append(name).Append(" changed>").ToString();
    }

    /// <summary>The text of <paramref name="current"/>, written after <paramref name="previous"/> in the same turn, or whole when there is none.</summary>
    public static string Of(string current, string? previous)
    {
        ArgumentNullException.ThrowIfNull(current);
        if (previous is null || Sections(current) is not { } now || Sections(previous) is not { } before)
        {
            return current;
        }

        var text = new StringBuilder(ChangedHeader);
        bool changed = false;
        foreach ((string name, string block) in now)
        {
            if (!before.Exists(earlier => string.Equals(earlier.Name, name, StringComparison.Ordinal) && string.Equals(earlier.Block, block, StringComparison.Ordinal)))
            {
                text.Append('\n').Append(block);
                changed = true;
            }
        }

        // A section that is gone is shown empty, so that what it said earlier is known to hold no more.
        foreach ((string name, _) in before.Where(earlier => !now.Exists(section => string.Equals(section.Name, earlier.Name, StringComparison.Ordinal))))
        {
            text.Append('\n').Append('<').Append(name).Append(">\n</").Append(name).Append('>');
            changed = true;
        }

        return changed ? text.ToString() : Unchanged;
    }

    /// <summary>
    /// <paramref name="messages"/> with every harness state where it was sent, written as <see cref="Lines"/> writes it after the state before
    /// it (the prompt-cache finding of 2026-12-11): what a wire that keeps the recorded states in view sends. A state is then written the
    /// same way in the request that sent it live and in every later one, so each request is the one before it with only new messages after
    /// it. The first state the request shows is whole; a user's message does not start afresh, as it does on the Anthropic wire, since the
    /// state before it still stands in view (a whole state at every turn of a goal's continuations took a third of the states kept on the
    /// bench). The same list when it holds no state.
    /// </summary>
    /// <param name="messages">The request's messages.</param>
    /// <param name="wholeAfter">
    /// When given, a state is written whole again once the last state written whole stands more than this many units (<see cref="SentUnits"/>)
    /// before it, counted from that state's start; null writes every later state of a turn as what changed. The rule reads only what
    /// stands before the state, so a state written whole stays whole in every later request that shows what stood before it.
    /// </param>
    public static IReadOnlyList<ModelMessage> InPlace(IReadOnlyList<ModelMessage> messages, int? wholeAfter = null)
    {
        ArgumentNullException.ThrowIfNull(messages);
        if (!messages.Any(static message => message is TailMessage))
        {
            return messages;
        }

        var written = new List<ModelMessage>(messages.Count);
        string? previous = null;
        long sinceWhole = 0;
        foreach (ModelMessage message in messages)
        {
            switch (message)
            {
                case TailMessage state:
                    bool whole = previous is null || sinceWhole > wholeAfter;
                    var form = new TailMessage(Lines(state.Text, whole ? null : previous));
                    written.Add(form);
                    previous = state.Text;
                    sinceWhole = whole ? form.Text.Length : sinceWhole + form.Text.Length;
                    continue;
                default:
                    written.Add(message);
                    break;
            }

            sinceWhole += SentUnits(message);
        }

        return written;
    }

    /// <summary>
    /// The units of <paramref name="message"/> that the distance back to the last whole state counts: a user's or a tool's text, an answer's
    /// text and its calls' names and arguments, a state as given. Reasoning is left out, as the local wire leaves it out. One function for
    /// the wire and for the compile that counts what the wire sends, so the two make the same choice.
    /// </summary>
    public static int SentUnits(ModelMessage message) => message switch
    {
        UserMessage user => user.Text.Length,
        TailMessage state => state.Text.Length,
        ToolResultMessage result => result.Content.Length,
        AssistantMessage answer => answer.Blocks.Sum(static block => block switch
        {
            TextBlock text => text.Text.Length,
            ToolCallBlock call => call.Name.Length + call.ArgumentsText.Length,
            _ => 0,
        }),
        _ => 0,
    };

    /// <summary>The sections of a state, each its name and its whole text with the tags; null when the state is not a run of sections.</summary>
    private static List<(string Name, string Block)>? Sections(string tail)
    {
        string[] lines = tail.Split('\n');
        var sections = new List<(string Name, string Block)>();
        for (int at = 0; at < lines.Length; at++)
        {
            if (Opening(lines[at]) is not { } name)
            {
                return null;
            }

            int end = Array.FindIndex(lines, at + 1, line => string.Equals(line, "</" + name + ">", StringComparison.Ordinal));
            if (end < 0 || sections.Exists(section => string.Equals(section.Name, name, StringComparison.Ordinal)))
            {
                return null;
            }

            sections.Add((name, string.Join('\n', lines[at..(end + 1)])));
            at = end;
        }

        return sections.Count > 0 ? sections : null;
    }

    /// <summary>The name of a line that opens a section, <c>&lt;name&gt;</c> with a name of lower-case letters, <c>_</c> and <c>-</c>; null otherwise.</summary>
    private static string? Opening(string line) =>
        line.Length > 2 && line[0] == '<' && line[^1] == '>' && line[1..^1].All(static c => char.IsAsciiLetterLower(c) || c is '_' or '-') ? line[1..^1] : null;
}
