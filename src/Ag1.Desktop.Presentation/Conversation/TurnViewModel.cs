namespace Ag1.Desktop.Presentation.Conversation;

/// <summary>
/// One turn of the transcript (v11 stage B): the Host's words of it, what streamed since, and the blocks they make. Each block
/// is made once for its place in the turn (its key: the prompt, the third text, the second group of calls) and then changed in
/// place, so the streamed text and the Host's recorded text are one block, and a block the reader opened stays open. The open
/// turn is simply the last one.
/// </summary>
public sealed class TurnViewModel
{
    private readonly Dictionary<string, TranscriptBlock> _byKey = new(StringComparer.Ordinal);
    private readonly List<TranscriptBlock> _shown = [];

    internal TurnViewModel(string turnId, long seq)
    {
        TurnId = turnId;
        Seq = seq;
    }

    /// <summary>The turn's id, as the Host formats it.</summary>
    public string TurnId { get; }

    /// <summary>The sequence number of its <c>turn.started</c>; the largest there is for a turn known only from its stream.</summary>
    public long Seq { get; private set; }

    /// <summary>The Host's latest words of the turn; null while only its stream is known.</summary>
    public TurnItem? Record { get; private set; }

    /// <summary>Whether the turn is still open.</summary>
    public bool IsOpen => Record?.IsOpen ?? true;

    /// <summary>The server's decode rate for the turn's request as it writes (C18), for example "44.8 tokens/s"; empty otherwise.</summary>
    public string LiveRate { get; internal set; } = string.Empty;

    /// <summary>Where an Ultra turn stands, in the Host's one line (<c>turn.ultra</c>); empty for any other turn.</summary>
    public string UltraLine { get; internal set; } = string.Empty;

    /// <summary>Whether its request failed part-way and is being sent again (<c>turn.retry</c>), until anything new streams.</summary>
    public bool Retrying { get; internal set; }

    /// <summary>Its blocks, in order.</summary>
    public IReadOnlyList<TranscriptBlock> Blocks => _shown;

    /// <summary>What the model's stream said last, for the running line (D-P8-65): a source, or <see cref="LiveSource.Working"/> for none since a tool started.</summary>
    internal LiveSource Signal { get; set; }

    /// <summary>The tool call the model writes now, while <see cref="Signal"/> is <see cref="LiveSource.Drafting"/>.</summary>
    internal (string Tool, int Call, long Chars, string? Target, int Run) Draft { get; set; }

    /// <summary>How far the server on this PC has read the prompt, while <see cref="Signal"/> is <see cref="LiveSource.Reading"/> (D-P8-74).</summary>
    internal (int Processed, int Total) Reading { get; set; }

    /// <summary>The tokens the server says it generated for the current request, and how many it had when the streams last showed something.</summary>
    internal (int Generated, int Seen) Tokens { get; set; }

    /// <summary>When anything last came from the model or the Host for the turn: the running line counts its silence from here.</summary>
    internal DateTimeOffset Heard { get; set; }

    /// <summary>When the desktop first saw the turn open; its time counts from here until the Host's start is read.</summary>
    internal DateTimeOffset OpenedAt { get; set; }

    /// <summary>The blocks the last layout kept but did not show, a group with nothing to say yet: they keep their state for when they do.</summary>
    internal IReadOnlySet<TranscriptBlock> Parked { get; set; } = new HashSet<TranscriptBlock>();

    /// <summary>The calls of its last group as last laid out, for the running line between two layouts.</summary>
    internal IReadOnlyList<ToolCallItem> LastCalls { get; set; } = [];

    /// <summary>Its prompt block when it took the owner's early bubble (<see cref="PendingPrompt"/>): shown before the Host's words come.</summary>
    internal PromptBlock? Adopted { get; set; }

    /// <summary>What streamed that the Host's words do not hold yet.</summary>
    internal LiveStream Live { get; } = new();

    /// <summary>The block the stream's last piece shows in, which a chunk of the same kind is appended to without laying the turn out again.</summary>
    internal TranscriptBlock? Streaming { get; set; }

    /// <summary>Takes the Host's words; false when they are those of an ended turn already shown, which never change.</summary>
    internal bool Take(TurnItem record)
    {
        if (Record is { IsOpen: false } shown && !record.IsOpen && shown.EndedSeq == record.EndedSeq && shown.ChangeRows.Count == record.ChangeRows.Count
            && string.Equals(shown.Offer?.State, record.Offer?.State, StringComparison.Ordinal))
        {
            return false;
        }

        Record = record;
        Seq = record.Seq;
        if (!record.IsOpen)
        {
            Live.Clear();
            LiveRate = string.Empty;
        }

        return true;
    }

    /// <summary>The block at <paramref name="key"/>, made by <paramref name="make"/> the first time.</summary>
    internal T Block<T>(string key, Func<T> make)
        where T : TranscriptBlock
    {
        if (_byKey.TryGetValue(key, out TranscriptBlock? made) && made is T kept)
        {
            return kept;
        }

        T block = make();
        _byKey[key] = block;
        return block;
    }

    /// <summary>
    /// Makes the turn's blocks <paramref name="wanted"/>, in place: each removal and insertion is told to the transcript by its
    /// index in the turn, so that it changes its own flat list in the same steps.
    /// </summary>
    internal void Arrange(IReadOnlyList<TranscriptBlock> wanted, Action<int> removeAt, Action<int, TranscriptBlock> insertAt)
    {
        var keep = new HashSet<TranscriptBlock>(wanted, ReferenceEqualityComparer.Instance);
        for (int index = _shown.Count - 1; index >= 0; index--)
        {
            if (!keep.Contains(_shown[index]))
            {
                if (!Parked.Contains(_shown[index]))
                {
                    _byKey.Remove(_shown[index].Key);
                }

                _shown.RemoveAt(index);
                removeAt(index);
            }
        }

        for (int index = 0; index < wanted.Count; index++)
        {
            if (index < _shown.Count && ReferenceEquals(_shown[index], wanted[index]))
            {
                continue;
            }

            int later = _shown.FindIndex(index, block => ReferenceEquals(block, wanted[index]));
            if (later >= 0)
            {
                _shown.RemoveAt(later);
                removeAt(later);
            }

            _shown.Insert(index, wanted[index]);
            insertAt(index, wanted[index]);
        }
    }
}
