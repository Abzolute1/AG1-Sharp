using System.Collections.ObjectModel;

namespace Ag1.Desktop.Presentation.Conversation;

/// <summary>
/// The transcript of one session (v11 stage B; audit D1, D2, D14, D18): stable turns, each of stable blocks, and every turn's
/// blocks in one flat list that the view virtualises. The Host's words and the stream change the blocks in place, reconciled by
/// their place in their turn; a chunk of text that goes on from the last one is appended to its block without laying anything
/// out again, so a 20,000-character answer costs its chunk, not itself. Changes to the list are the fewest inserts and removes
/// that make it right, and the blocks that arrive while the reader watches are marked to fade in once.
/// </summary>
public sealed class TranscriptViewModel
{
    private readonly TimeProvider _time;
    private readonly List<TurnViewModel> _turns = [];
    private readonly Dictionary<string, TurnViewModel> _byId = new(StringComparer.Ordinal);
    private readonly NoticeBlock _notice = new();
    private readonly HashSet<string> _asking = new(StringComparer.Ordinal);
    private bool _watched;

    /// <summary>An empty transcript that reads the time from <paramref name="time"/>.</summary>
    public TranscriptViewModel(TimeProvider time)
    {
        ArgumentNullException.ThrowIfNull(time);
        _time = time;
        Pending = new PendingPrompt(this, time);
    }

    /// <summary>The owner's message as it leaves, at the end until a turn of the Host's takes its place.</summary>
    public PendingPrompt Pending { get; }

    /// <summary>Where an opened row reads what its step gave (<c>conversation.result</c>); none for a transcript with no connection.</summary>
    internal CallResults? Results { get; set; }

    /// <summary>Whether a new reasoning block starts unfolded: the owner's last choice, which the shell shares between its transcripts.</summary>
    public ThinkingFold Thoughts { get; set; } = new();

    /// <summary>Every block of every turn, oldest first, then the notice when there is one.</summary>
    public ObservableCollection<TranscriptBlock> Blocks { get; } = [];

    /// <summary>The turns, oldest first.</summary>
    public IReadOnlyList<TurnViewModel> Turns => _turns;

    /// <summary>The open turn: the last one, while it runs; null otherwise.</summary>
    public TurnViewModel? Open => _turns.Count > 0 && _turns[^1].IsOpen ? _turns[^1] : null;

    /// <summary>Whether the notice shows.</summary>
    public bool HasNotice => Blocks.Count > 0 && ReferenceEquals(Blocks[^1], _notice);

    /// <summary>
    /// Takes the Host's words of <paramref name="read"/>: each turn is laid out again in place, a turn not shown yet is put in its
    /// place by sequence, and what the stream held that the words now hold is let go. A turn already open when the conversation
    /// is first read had calls before its stream was followed: its stream is placed after them.
    /// </summary>
    public void Apply(IReadOnlyList<TurnItem> read)
    {
        ArgumentNullException.ThrowIfNull(read);
        foreach (TurnItem record in read)
        {
            TurnViewModel turn = Turn(record.TurnId, record.Seq, owners: record.GoalTurn is null);
            if (!_watched && record.IsOpen && turn.Live.IsFresh)
            {
                turn.Live.Base = TurnPlaces.Of(record).Calls;
            }

            if (turn.Take(record))
            {
                turn.Live.Prune(record);
                Place(turn);
                Lay(turn);
            }
        }

        _watched = true;
    }

    /// <summary>Text of turn <paramref name="turnId"/> as it streams.</summary>
    public void Text(string turnId, string text)
    {
        TurnViewModel turn = Turn(turnId, long.MaxValue);
        if (!turn.IsOpen || turn.Live.Recorded(LiveStream.EntryKind.Text))
        {
            return;
        }

        bool goesOn = turn.Live.Entries is [.., { Kind: LiveStream.EntryKind.Text }] && !turn.Retrying;
        turn.Retrying = false;
        turn.Live.Text(text);
        Heard(turn, LiveSource.Answer);
        if (goesOn && turn.Streaming is AnswerBlock streaming)
        {
            streaming.Append(text);
            Refresh(turn);
            return;
        }

        Lay(turn);
    }

    /// <summary>
    /// Reflects a change in visibility immediately, including previous answers. The Host's record,
    /// pending message, model settings and any live text accumulated while hidden stay untouched.
    /// </summary>
    public void RefreshThinking()
    {
        foreach (TurnViewModel turn in _turns)
        {
            if (turn.Record?.Answers.Any(static answer => answer.HasThinking) == true
                || turn.Live.Entries.Any(static entry => entry.Kind == LiveStream.EntryKind.Thinking))
            {
                Lay(turn);
            }
        }
    }

    /// <summary>Thinking of turn <paramref name="turnId"/> as it streams.</summary>
    public void Thinking(string turnId, string text)
    {
        TurnViewModel turn = Turn(turnId, long.MaxValue);
        if (!turn.IsOpen || turn.Live.Recorded(LiveStream.EntryKind.Thinking))
        {
            return;
        }

        bool goesOn = turn.Live.Entries is [.., { Kind: LiveStream.EntryKind.Thinking }] && !turn.Retrying;
        turn.Retrying = false;
        turn.Live.Thinking(text);
        Heard(turn, LiveSource.Thinking);
        if (goesOn && Thoughts.Hidden)
        {
            // Hidden deltas update the live status without rebuilding all the blocks each token.
            Refresh(turn);
            return;
        }

        if (goesOn && turn.Streaming is ThinkingBlock streaming)
        {
            streaming.Append(text);
            Refresh(turn);
            return;
        }

        Lay(turn);
    }

    /// <summary>A tool call of turn <paramref name="turnId"/> as the stream reports it.</summary>
    public void Tool(string turnId, LiveToolItem call)
    {
        ArgumentNullException.ThrowIfNull(call);
        TurnViewModel turn = Turn(turnId, long.MaxValue);
        if (turn.IsOpen)
        {
            turn.Retrying = false;
            turn.Live.Tool(call);

            // A tool that starts ends what the model's stream said: the answer is whole, and the tool is what happens now.
            Heard(turn, LiveSource.Working);
            Lay(turn);
        }
    }

    /// <summary>
    /// What the model of turn <paramref name="turnId"/> does that its streams do not show (<c>turn.activity</c>, D-P8-65): it was asked and
    /// nothing came back yet, or it writes a call of <paramref name="tool"/>, the <paramref name="call"/>th of its answer, with
    /// <paramref name="chars"/> characters written so far, aimed at <paramref name="target"/> once that is known; or the server on this PC has
    /// read <paramref name="processed"/> of the prompt's <paramref name="total"/> tokens, or is not answering (D-P8-74).
    /// </summary>
    public void Activity(string turnId, string state, string tool, int call, long chars, string? target, int processed = 0, int total = 0)
    {
        TurnViewModel turn = Turn(turnId, long.MaxValue);
        if (turn.IsOpen && TurnSignals.Activity(turn, state, tool, call, chars, target, processed, total, _time.GetUtcNow()))
        {
            Refresh(turn);
        }
    }

    /// <summary>An approval of the session waits for the person (<c>approval.requested</c>): the running line says so until it closes.</summary>
    public void Ask(string approvalId, bool open)
    {
        if (open ? _asking.Add(approvalId) : _asking.Remove(approvalId))
        {
            if (Open is { } turn)
            {
                Refresh(turn);
            }
        }
    }

    /// <summary>Where Ultra turn <paramref name="turnId"/> stands now, in the Host's one line: its running group says it.</summary>
    public void Ultra(string turnId, string line)
    {
        TurnViewModel turn = Turn(turnId, long.MaxValue);
        if (turn.IsOpen && !string.Equals(turn.UltraLine, line, StringComparison.Ordinal))
        {
            turn.UltraLine = line ?? string.Empty;
            Lay(turn);
        }
    }

    /// <summary>The server's decode rate for turn <paramref name="turnId"/>'s request as it writes (C18).</summary>
    public void Rate(string turnId, string rate, int generated = 0)
    {
        TurnViewModel turn = Turn(turnId, long.MaxValue);
        if (turn.IsOpen)
        {
            turn.LiveRate = rate ?? string.Empty;
            if (TurnSignals.Rate(turn, generated, _time.GetUtcNow()))
            {
                // The server generated more: the model is not silent.
                Refresh(turn);
            }
        }
    }

    /// <summary>
    /// The request of turn <paramref name="turnId"/> failed part-way and is sent again (audit 2026-12-02, P13): the text and thinking it
    /// streamed since its last calls are let go, the turn's line says "Retrying" until the next attempt streams anew.
    /// </summary>
    public void Withdraw(string turnId)
    {
        TurnViewModel turn = Turn(turnId, long.MaxValue);
        if (turn.IsOpen)
        {
            // The cut answer goes, and the line under the turn says, quietly, that it is being asked again.
            _ = turn.Live.WithdrawAnswer();
            turn.Retrying = true;
            Heard(turn, LiveSource.Working);
            turn.Tokens = (0, 0);
            Lay(turn);
        }
    }

    /// <summary>What streamed was not whole (a resync): it is let go, and the Host's words alone are shown until the next read.</summary>
    public void DropStream()
    {
        foreach (TurnViewModel turn in _turns.Where(static turn => !turn.Live.IsEmpty || turn.LiveRate.Length > 0 || turn.Record is null).ToList())
        {
            turn.Live.Clear();
            turn.LiveRate = string.Empty;
            if (turn.Record is null)
            {
                Remove(turn);
            }
            else
            {
                Lay(turn);
            }
        }
    }

    /// <summary>
    /// Opens the latest change to <paramref name="path"/> in place (the Changes panel's Review): its group and its row, whose detail
    /// is the diff. Returns the group index and the row to bring into view, or null if no shown call changed the file.
    /// </summary>
    public (int Index, WorkRow Row)? Reveal(string path)
    {
        if (string.IsNullOrEmpty(path))
        {
            return null;
        }

        string wanted = path.Replace('\\', '/');
        for (int index = Blocks.Count - 1; index >= 0; index--)
        {
            if (Blocks[index] is WorkBlock work && work.Rows.LastOrDefault(row => string.Equals(row.ChangedPath, wanted, StringComparison.Ordinal)) is { } row)
            {
                work.Open();
                if (row.IsFolded)
                {
                    work.ShowAllRows();
                }

                row.Open();
                return (index, row);
            }
        }

        return null;
    }

    /// <summary>Shows <paramref name="text"/> as the notice at the transcript's end; null takes it away.</summary>
    public void Notice(string? text)
    {
        if (text is null)
        {
            if (HasNotice)
            {
                Blocks.RemoveAt(Blocks.Count - 1);
            }

            return;
        }

        _notice.Text = text;
        if (!HasNotice)
        {
            Blocks.Add(_notice);
        }
    }

    private TurnViewModel Turn(string turnId, long seq, bool owners = true)
    {
        if (_byId.TryGetValue(turnId, out TurnViewModel? known))
        {
            return known;
        }

        var turn = new TurnViewModel(turnId, seq);
        _byId[turnId] = turn;
        int at = _turns.Count;
        while (at > 0 && _turns[at - 1].Seq > seq)
        {
            at--;
        }

        _turns.Insert(at, turn);
        if (owners && Pending.Hand(turn, seq) is not null)
        {
            Lay(turn);
        }

        return turn;
    }

    /// <summary>Moves a turn whose sequence became known to its place among the others, with its blocks.</summary>
    private void Place(TurnViewModel turn)
    {
        int at = _turns.IndexOf(turn);
        bool before = at > 0 && _turns[at - 1].Seq > turn.Seq;
        bool after = at < _turns.Count - 1 && _turns[at + 1].Seq < turn.Seq;
        if (!before && !after)
        {
            return;
        }

        int offset = Offset(at);
        for (int index = turn.Blocks.Count - 1; index >= 0; index--)
        {
            Blocks.RemoveAt(offset + index);
        }

        _turns.RemoveAt(at);
        int to = 0;
        while (to < _turns.Count && _turns[to].Seq < turn.Seq)
        {
            to++;
        }

        int start = Offset(to);
        _turns.Insert(to, turn);
        for (int index = 0; index < turn.Blocks.Count; index++)
        {
            Blocks.Insert(start + index, turn.Blocks[index]);
        }
    }

    private void Heard(TurnViewModel turn, LiveSource signal) => TurnSignals.Heard(turn, signal, _time.GetUtcNow());

    /// <summary>Says on the running line of <paramref name="turn"/> what it does now, without laying the turn out again.</summary>
    private void Refresh(TurnViewModel turn)
    {
        if (turn.Blocks.OfType<StatusBlock>().LastOrDefault() is { } status)
        {
            TurnLayout.Status(turn, status, _asking.Count > 0, _time.GetUtcNow());
            return;
        }

        Lay(turn);
    }

    private void Lay(TurnViewModel turn)
    {
        IReadOnlyList<TranscriptBlock> wanted = TurnLayout.Of(turn, _time.GetUtcNow(), Results, _asking.Count > 0, Thoughts);
        int offset = Offset(_turns.IndexOf(turn));
        turn.Arrange(
            wanted,
            index => Blocks.RemoveAt(offset + index),
            (index, block) =>
            {
                if (_watched && !ReferenceEquals(block, turn.Adopted))
                {
                    block.Enter();
                }

                Blocks.Insert(offset + index, block);
            });
    }

    private void Remove(TurnViewModel turn)
    {
        int offset = Offset(_turns.IndexOf(turn));
        for (int index = turn.Blocks.Count - 1; index >= 0; index--)
        {
            Blocks.RemoveAt(offset + index);
        }

        _turns.Remove(turn);
        _byId.Remove(turn.TurnId);
    }

    /// <summary>Where the blocks of the turn at <paramref name="at"/> start: counted from the end, so the open turn's costs nothing.</summary>
    private int Offset(int at)
    {
        int offset = Blocks.Count - (HasNotice ? 1 : 0) - Pending.Count;
        for (int index = _turns.Count - 1; index >= at; index--)
        {
            offset -= _turns[index].Blocks.Count;
        }

        return offset;
    }
}
