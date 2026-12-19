using System.Globalization;

namespace Ag1.Desktop.Presentation.Conversation;

/// <summary>
/// What the running line of an open turn says (D-P8-65), from what the Host has sent and nothing else, the most specific first: an
/// approval that waits for the person; a retry; what the model's stream shows since the last tool started (a tool call it writes, its
/// reasoning, its answer, tokens the streams do not show, or that it was asked and nothing came back yet); a tool that runs, several
/// quick ones of a kind counted; and only when nothing at all is known, "Working".
/// </summary>
internal static class LiveLine
{
    /// <summary>The same activity for an image model and a chat model calling its image tool.</summary>
    public static LiveText Image(bool editing) => editing
        ? new(LiveSource.EditingImage, "Editing image", string.Empty)
        : new(LiveSource.CreatingImage, "Creating image", string.Empty);

    /// <summary>The line of <paramref name="turn"/>, the calls of its last group being <paramref name="calls"/>.</summary>
    public static LiveText Of(TurnViewModel turn, IReadOnlyList<ToolCallItem> calls, bool asking)
    {
        if (asking)
        {
            return new(LiveSource.Asking, "Waiting for your answer", string.Empty);
        }

        if (turn.Retrying)
        {
            return new(LiveSource.Retrying, "Retrying", string.Empty);
        }

        switch (turn.Signal)
        {
            case LiveSource.Drafting:
                (string Tool, int Call, long Chars, string? Target, int Run) draft = turn.Draft;
                (string head, string detail) = LivePhrases.Drafting(draft.Tool, draft.Target, draft.Chars, draft.Run);
                return new(LiveSource.Drafting, head, detail);
            case LiveSource.Thinking:
                return new(LiveSource.Thinking, "Thinking", string.Empty);
            case LiveSource.Answer:
                return new(LiveSource.Answer, "Writing", string.Empty);
            case LiveSource.Generating:
                return new(LiveSource.Generating, "Generating", string.Create(CultureInfo.CurrentCulture, $"{turn.Tokens.Generated:N0} tokens"));
            case LiveSource.Waiting:
                return new(LiveSource.Waiting, "Waiting for the model", string.Empty);
            case LiveSource.Reading:
                return new(LiveSource.Reading, "Reading the conversation", string.Create(CultureInfo.CurrentCulture, $"{turn.Reading.Processed:N0} of {turn.Reading.Total:N0} tokens"));
            case LiveSource.CreatingImage:
                return Image(editing: false);
            case LiveSource.EditingImage:
                return Image(editing: true);
            case LiveSource.ServerAway:
                return new(LiveSource.ServerAway, "The model server on this PC is not answering yet", "waiting for it to start");
        }

        return Running(turn, calls) ?? new(LiveSource.Working, "Working", string.Empty);
    }

    /// <summary>
    /// The running call of the group, said alone or, in a run of calls of its kind, counted: "7 of 11" when the Host's record lists the
    /// run whole, "7" while only the stream has told of them.
    /// </summary>
    private static LiveText? Running(TurnViewModel turn, IReadOnlyList<ToolCallItem> calls)
    {
        int running = -1;
        for (int index = 0; index < calls.Count; index++)
        {
            if (calls[index].IsRunning)
            {
                running = index;
                break;
            }
        }

        if (running < 0)
        {
            return null;
        }

        ToolCallItem call = calls[running];
        string kind = ToolKinds.Of(call.Tool, call.Arguments);
        if (string.Equals(kind, ToolKinds.Agent, StringComparison.Ordinal) && turn.UltraLine is { Length: > 0 } ultra)
        {
            return new(LiveSource.Running, ultra, string.Empty);
        }

        int first = running;
        while (first > 0 && string.Equals(ToolKinds.Of(calls[first - 1].Tool, calls[first - 1].Arguments), kind, StringComparison.Ordinal))
        {
            first--;
        }

        int last = running;
        while (last < calls.Count - 1 && string.Equals(ToolKinds.Of(calls[last + 1].Tool, calls[last + 1].Arguments), kind, StringComparison.Ordinal))
        {
            last++;
        }

        if (first == last)
        {
            return new(LiveSource.Running, LivePhrases.Running(call), string.Empty);
        }

        bool whole = !calls.Skip(first).Take(last - first + 1).Any(static one => string.Equals(one.CallId, "live", StringComparison.Ordinal));
        (string head, string detail) = LivePhrases.Counted(kind, call.Tool, running - first + 1, whole ? last - first + 1 : null);
        return new(LiveSource.Running, head, detail);
    }
}
