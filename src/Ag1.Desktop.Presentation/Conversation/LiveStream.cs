using System.Text;

namespace Ag1.Desktop.Presentation.Conversation;

/// <summary>
/// What an open turn streamed (v11 stage B): its thinking, its text and its tool calls, in the order they arrived, each placed
/// by how many calls the turn had started before it. The Host's words place their steps the same way, so a piece is the Host's
/// once a recorded step at its place has its kind of content, and a call is once the Host records that many calls, whatever
/// order the stream and the reads arrive in. A call's end the stream reported is kept until the Host's words show it ended.
/// </summary>
internal sealed class LiveStream
{
    private readonly List<Entry> _entries = [];
    private int _started;
    private TurnPlaces? _recorded;

    /// <summary>A journal read can overtake text still in the pipe, especially after a resync.</summary>
    public bool Recorded(EntryKind kind) => _recorded?.Holds(kind, Base + _started) == true;

    /// <summary>The pieces, in order.</summary>
    public IReadOnlyList<Entry> Entries => _entries;

    /// <summary>
    /// How many calls the turn had started before its stream was followed: the Host's count when the turn was already open as
    /// the conversation was first read, zero for a turn that started while it was watched.
    /// </summary>
    public int Base { get; set; }

    /// <summary>Whether anything is held.</summary>
    public bool IsEmpty => _entries.Count == 0;

    /// <summary>Whether no event of the turn has been followed yet, so that its base may still be set.</summary>
    public bool IsFresh => _started == 0 && _entries.Count == 0;

    public void Text(string text) => Piece(EntryKind.Text).Text.Append(text);

    public void Thinking(string text) => Piece(EntryKind.Thinking).Text.Append(text);

    public void Tool(LiveToolItem call)
    {
        if (call.IsRunning)
        {
            Piece(EntryKind.Tools).Calls.Add(new LiveCall(call, Base + _started++));
            return;
        }

        // An end belongs to the last call of the tool still running, its summary kept from its start.
        for (int entry = _entries.Count - 1; entry >= 0; entry--)
        {
            List<LiveCall> calls = _entries[entry].Calls;
            for (int index = calls.Count - 1; index >= 0; index--)
            {
                if (calls[index].Call.IsRunning && string.Equals(calls[index].Call.Tool, call.Tool, StringComparison.Ordinal))
                {
                    calls[index] = calls[index] with { Call = call with { Summary = calls[index].Call.Summary, Description = calls[index].Call.Description } };
                    return;
                }
            }
        }
    }

    /// <summary>The call at <paramref name="index"/> among the turn's calls, as the stream reported it; null when it is not held.</summary>
    public LiveCall? Call(int index) => _entries.SelectMany(static entry => entry.Calls).FirstOrDefault(call => call.Index == index);

    /// <summary>Lets go what the Host's words of <paramref name="record"/> hold, keeping the calls they show running, whose end may still come.</summary>
    public void Prune(TurnItem record)
    {
        TurnPlaces places = TurnPlaces.Of(record);
        _recorded = record.IsOpen ? places : null;
        foreach (Entry entry in _entries)
        {
            entry.Calls.RemoveAll(call => call.Index < places.Calls && !places.IsRunning(call.Index));
        }

        _entries.RemoveAll(entry => entry.Kind == EntryKind.Tools ? entry.Calls.Count == 0 : places.Holds(entry.Kind, entry.Position));
    }

    /// <summary>
    /// Lets go the text and thinking streamed after the last calls (audit 2026-12-02, P13): an attempt that failed, whose answer
    /// the retry streams anew; its calls never ran, as calls run only after an answer stops. False when there was none.
    /// </summary>
    public bool WithdrawAnswer()
    {
        int kept = _entries.FindLastIndex(static entry => entry.Kind == EntryKind.Tools) + 1;
        int removed = _entries.Count - kept;
        _entries.RemoveRange(kept, removed);
        return removed > 0;
    }

    /// <summary>Forgets what streamed, as after a resync: the count of calls started stays, so later pieces keep their places.</summary>
    public void Clear() => _entries.Clear();

    private Entry Piece(EntryKind kind)
    {
        if (_entries.Count > 0 && _entries[^1].Kind == kind)
        {
            return _entries[^1];
        }

        var entry = new Entry(kind, Base + _started);
        _entries.Add(entry);
        return entry;
    }

    /// <summary>What a piece is.</summary>
    internal enum EntryKind
    {
        Thinking,
        Text,
        Tools,
    }

    /// <summary>One piece: thinking or text as it grows, or a run of calls, placed after <see cref="Position"/> calls of the turn.</summary>
    internal sealed class Entry(EntryKind kind, int position)
    {
        public EntryKind Kind { get; } = kind;

        public int Position { get; } = position;

        public StringBuilder Text { get; } = new();

        public List<LiveCall> Calls { get; } = [];
    }

    /// <summary>A call as the stream reported it, and its place among the turn's calls.</summary>
    internal sealed record LiveCall(LiveToolItem Call, int Index);
}
