using System.Globalization;

namespace Ag1.Desktop.Presentation.Conversation;

/// <summary>
/// Lays one turn out as blocks, in the order things happened (v11 stage B; Session-v11's work list): the prompt; then each step's
/// thinking, its text and its calls, a run of calls between two texts being one work group and a submitted plan a section of its
/// own; then how it ended and, while it runs and no call shows its own running state, what it is doing now. The files a turn
/// changed are not a block of the transcript: each edit opens to its diff from its own row, and the session's changes are in the
/// panel. The Host's words come first and what streamed
/// beyond them after, numbered on from them, so a streamed block and the Host's later words of it have the same key and are
/// one block; a streamed piece the Host's words already hold (<see cref="TurnPlaces"/>) is theirs, never shown twice.
/// </summary>
internal sealed class TurnLayout
{
    private readonly TurnViewModel _turn;
    private readonly string _id;
    private readonly bool _open;
    private readonly TurnItem? _record;
    private readonly List<TranscriptBlock> _wanted = [];
    private readonly List<(WorkBlock Block, List<ToolCallItem> Calls)> _groups = [];
    private readonly List<(AnswerBlock Block, int Request)> _texts = [];
    private readonly List<ToolCallItem> _calls = [];
    private readonly TurnPlaces _places;
    private readonly DateTimeOffset _now;
    private readonly CallResults? _results;
    private (WorkBlock Block, List<ToolCallItem> Calls)? _group;
    private int _thoughts;
    private int _plans;
    private int _mockups;
    private int _liveRows;
    private AnswerItem? _answer;
    private readonly Dictionary<WorkBlock, (long Ms, int Request)> _modelTime = [];

    private readonly bool _asking;
    private readonly ThinkingFold? _thoughtsFold;

    private TurnLayout(TurnViewModel turn, DateTimeOffset now, CallResults? results, bool asking, ThinkingFold? thoughts)
    {
        _thoughtsFold = thoughts;
        _turn = turn;
        _now = now;
        _results = results;
        _asking = asking;
        _id = turn.TurnId;
        _open = turn.IsOpen;
        _record = turn.Record;
        _places = TurnPlaces.Of(turn.Record);
    }

    /// <summary>
    /// The blocks of <paramref name="turn"/> as it stands at <paramref name="now"/>, each updated in place; its rows read what their steps
    /// gave through <paramref name="results"/>; a new reasoning block starts folded or not as <paramref name="thoughts"/> says.
    /// </summary>
    public static IReadOnlyList<TranscriptBlock> Of(TurnViewModel turn, DateTimeOffset now, CallResults? results = null, bool asking = false, ThinkingFold? thoughts = null)
    {
        var layout = new TurnLayout(turn, now, results, asking, thoughts);
        layout.Recorded();
        if (layout._open)
        {
            layout.Streamed();
        }
        else
        {
            turn.Streaming = null;
        }

        layout.Close();
        return layout._wanted;
    }

    private void Recorded()
    {
        if (_record is null)
        {
            // Known only from its stream: the owner's message it took from the early bubble heads it until the Host's words come.
            if (_turn.Adopted is { } adopted)
            {
                _wanted.Add(adopted);
            }

            return;
        }

        if (_record.GoalTurn is { } goalTurn)
        {
            // A turn the harness started to carry the goal on is its quiet line, never a message of the owner's (plan revision 171).
            ContinuedBlock continued = _turn.Block("continued", () => new ContinuedBlock(_id));
            continued.Show(_record.Prompt, _record.PromptTruncated, goalTurn);
            _wanted.Add(continued);
        }
        else
        {
            PromptBlock prompt = _turn.Block("prompt", () => new PromptBlock(_id));
            prompt.Show(_record.Prompt, _record.PromptTruncated, _results?.Images);
            _wanted.Add(prompt);
        }

        // The skills the turn reads, under what began it (skills of 2026-12-10): one quiet line with an open book.
        if (_record.Skills.Count > 0)
        {
            SkillBlock skills = _turn.Block("skills", () => new SkillBlock(_id));
            skills.Show(_record.Skills);
            _wanted.Add(skills);
        }

        foreach (AnswerItem answer in _record.Answers)
        {
            if (answer.HasThinking && _thoughtsFold?.Hidden != true)
            {
                Thought().Show(answer.Thinking, answer.Request, arriving: false);
            }

            if (answer.HasBody)
            {
                AnswerBlock text = Text(answer.Request);
                text.Show(answer.Text, answer.TextTruncated);
                text.Show(new PictureShelf(answer.Images, _results?.Images));
            }

            _answer = answer;
            foreach (ToolCallItem call in answer.CallItems)
            {
                Call(call);
            }

            _answer = null;
            if (answer.Steering is { Length: > 0 } update)
            {
                string key = "update" + answer.Request.ToString(CultureInfo.InvariantCulture);
                PromptBlock message = _turn.Block(key, () => new PromptBlock(_id, key));
                message.ShowUpdate(update);
                _wanted.Add(message);
                _group = null;
            }
        }
    }

    private void Call(ToolCallItem call)
    {
        _calls.Add(call);
        if (string.Equals(call.Tool, "submit_plan", StringComparison.Ordinal) && PlanBlock.TryRead(call.Arguments, out var plan))
        {
            string key = "plan" + (++_plans).ToString(CultureInfo.InvariantCulture);
            PlanBlock section = _turn.Block(key, () => new PlanBlock(_id, key));
            section.Show(plan);
            _wanted.Add(section);
            _group = null;
            return;
        }

        // A call the Host's words show running that the stream reported ended shows its end.
        string? ended = call.IsRunning && _turn.Live.Call(_calls.Count - 1) is { Call.IsRunning: false } live ? (live.Call.IsProblem ? "failed" : "done") : null;
        (WorkBlock block, List<ToolCallItem> calls) = Group();
        ToolCallItem shown = ended is null ? call : call with { Outcome = ended, Level = null };
        WorkRow row = block.Row(calls.Count, call.AutomationId);
        row.Results = _results;
        row.Show(shown, _now, _answer?.Request ?? 0);
        if (_answer is { } answer && (!_modelTime.TryGetValue(block, out (long Ms, int Request) spent) || spent.Request != answer.Request))
        {
            // The model's time for the request that asked for these calls, once per request.
            _modelTime[block] = (_modelTime.GetValueOrDefault(block).Ms + answer.ElapsedMs, answer.Request);
        }

        calls.Add(shown);

        // A mockup shown is a card of its own after the step that showed it (2026-12-10), with Show to bring it forward again.
        if (string.Equals(call.Tool, ToolKinds.Mockup, StringComparison.Ordinal) && !shown.IsRunning && !shown.IsProblem)
        {
            string key = "mockup" + (++_mockups).ToString(CultureInfo.InvariantCulture);
            MockupBlock card = _turn.Block(key, () => new MockupBlock(_id, key));
            card.Show(shown, _answer?.Request ?? 0, _results);
            _wanted.Add(card);
            _group = null;
        }
    }

    private void Streamed()
    {
        IReadOnlyList<LiveStream.Entry> entries = _turn.Live.Entries;
        _turn.Streaming = null;
        for (int index = 0; index < entries.Count; index++)
        {
            LiveStream.Entry entry = entries[index];
            bool last = index == entries.Count - 1;
            if (entry.Kind != LiveStream.EntryKind.Tools && _places.Holds(entry.Kind, entry.Position))
            {
                // The Host's words already hold this piece: their block shows it.
                continue;
            }

            switch (entry.Kind)
            {
                case LiveStream.EntryKind.Thinking when _thoughtsFold?.Hidden == true:
                    // The ordinary, shimmering status line keeps the time and the word "Thinking".
                    break;
                case LiveStream.EntryKind.Thinking:
                    ThinkingBlock thought = Thought();
                    thought.Show(entry.Text.ToString(), request: 0, arriving: last);
                    thought.Live(_thoughts);
                    _turn.Streaming = last ? thought : null;
                    break;
                case LiveStream.EntryKind.Text:
                    AnswerBlock text = Text(request: 0);
                    text.Show(entry.Text.ToString(), cut: false);
                    text.Show(PictureShelf.Arriving);
                    _turn.Streaming = last ? text : null;
                    break;
                default:
                    foreach (LiveStream.LiveCall call in entry.Calls.Where(call => call.Index >= _places.Calls && !string.Equals(call.Call.Tool, "submit_plan", StringComparison.Ordinal)))
                    {
                        (WorkBlock block, List<ToolCallItem> calls) = Group();
                        WorkRow live = block.Row(calls.Count, string.Create(CultureInfo.InvariantCulture, $"conversation.call.{_id}.live{++_liveRows}"));
                        live.Results = _results;
                        live.Show(call.Call, _now);
                        calls.Add(new ToolCallItem(_id, "live", call.Call.Tool, call.Call.Summary, string.Empty, call.Call.State switch
                        {
                            "started" => "running",
                            "failed" => "failed",
                            _ => "done",
                        }, null, call.Call.Sources));
                    }

                    break;
            }
        }
    }

    private void Close()
    {
        var silent = new HashSet<TranscriptBlock>(ReferenceEqualityComparer.Instance);
        for (int index = 0; index < _groups.Count; index++)
        {
            (WorkBlock block, List<ToolCallItem> calls) = _groups[index];
            block.Keep(calls.Count);
            bool running = _open && calls.Any(static call => call.IsRunning);
            block.Watch(running, _now);

            // Folded from the start (2026-12-04): its line says what its finished steps did, the time only once the group ended and only
            // when worth saying; what runs is the running line's. A group with nothing finished yet has nothing to say and draws nothing.
            string line = GroupWords.Line(calls, running ? null : Worked(block, calls));
            block.Settle(line, running, [.. calls.Select(static call => ToolKinds.Of(call.Tool, call.Arguments))]);
            if (line.Length == 0)
            {
                silent.Add(block);
            }
        }

        _wanted.RemoveAll(silent.Contains);
        _turn.Parked = silent;
        _turn.LastCalls = _groups.Count > 0 ? _groups[^1].Calls : [];

        for (int index = 0; index < _texts.Count; index++)
        {
            (AnswerBlock block, int request) = _texts[index];
            block.Name(!_open && request > 0
                ? string.Create(CultureInfo.InvariantCulture, $"conversation.answer.{_id}.{request}")
                : index == _texts.Count - 1 ? "conversation.live" : string.Create(CultureInfo.InvariantCulture, $"conversation.live.{index + 1}"));
            block.Act(!_open && _record is { HasCopy: true } && index == _texts.Count - 1, _record?.CopyText ?? string.Empty, _record?.Rate ?? string.Empty);
        }



        if (!_open && _record is { OutcomeLine.Length: > 0 })
        {
            OutcomeBlock outcome = _turn.Block("outcome", () => new OutcomeBlock(_id));
            outcome.Show(_record.OutcomeLine, _record.Outcome is Ag1.Contracts.Events.TurnOutcome.Failed or Ag1.Contracts.Events.TurnOutcome.Interrupted);
            _wanted.Add(outcome);
        }

        // The replies offered for the question that ended it (2026-12-10): the turn's last block, so the card sits above the message box.
        if (!_open && _record?.Offer is { } offer)
        {
            OfferBlock card = _turn.Block("offer", () => new OfferBlock(_id));
            card.Show(offer, _record.Answers.LastOrDefault(static answer => answer.HasText)?.Text ?? string.Empty);
            _wanted.Add(card);
        }

        // The one running line of an open turn says what happens now, whatever it is (D-P8-65).
        if (_open)
        {
            StatusBlock status = _turn.Block("status", () => new StatusBlock(_id));
            Status(_turn, status, _asking, _now);
            _wanted.Add(status);
        }
    }

    /// <summary>Shows on <paramref name="status"/> what <paramref name="turn"/> does at <paramref name="now"/>.</summary>
    internal static void Status(TurnViewModel turn, StatusBlock status, bool asking, DateTimeOffset now)
    {
        if (turn.OpenedAt == default)
        {
            turn.OpenedAt = now;
        }

        DateTimeOffset since = turn.Record?.StartedUtc ?? turn.OpenedAt;
        DateTimeOffset heard = turn.Heard == default ? turn.OpenedAt : turn.Heard;
        status.Show(LiveLine.Of(turn, turn.LastCalls, asking), heard, since, now, turn.Streaming as ThinkingBlock);
    }

    /// <summary>
    /// How long an ended group worked: for a turn that ended with one group, the turn's own time by the journal; else as the desktop
    /// watched it, from its first running call to the end of its last; else the model's time on the requests that asked for its calls,
    /// with, once the turn ended, the time its tools took between requests shared out by its number of calls. Null when nothing says.
    /// </summary>
    private long? Worked(WorkBlock block, List<ToolCallItem> calls)
    {
        if (!_open && _groups.Count == 1 && _record?.ElapsedMs is { } whole)
        {
            return whole;
        }

        if (block.WatchedMs is { } watched)
        {
            return watched;
        }

        if (!_open && _record?.ElapsedMs is { } total)
        {
            long tools = Math.Max(0, total - _record.Answers.Sum(static answer => answer.ElapsedMs));
            int allCalls = _groups.Sum(static group => group.Calls.Count);
            return _modelTime.GetValueOrDefault(block).Ms + (allCalls == 0 ? 0 : tools * calls.Count / allCalls);
        }

        return _modelTime.GetValueOrDefault(block).Ms is > 0 and var model ? model : null;
    }

    private ThinkingBlock Thought()
    {
        string key = "thinking" + (++_thoughts).ToString(CultureInfo.InvariantCulture);
        ThinkingBlock block = _turn.Block(key, () => new ThinkingBlock(_id, key, _thoughtsFold));
        _wanted.Add(block);
        _group = null;
        return block;
    }

    private AnswerBlock Text(int request)
    {
        string key = "text" + (_texts.Count + 1).ToString(CultureInfo.InvariantCulture);
        AnswerBlock block = _turn.Block(key, () => new AnswerBlock(_id, key));
        _texts.Add((block, request));
        _wanted.Add(block);
        _group = null;
        return block;
    }

    private (WorkBlock Block, List<ToolCallItem> Calls) Group()
    {
        if (_group is { } open)
        {
            return open;
        }

        int ordinal = _groups.Count + 1;
        string key = "work" + ordinal.ToString(CultureInfo.InvariantCulture);
        (WorkBlock Block, List<ToolCallItem> Calls) group = (_turn.Block(key, () => new WorkBlock(_id, key, ordinal)), []);
        _groups.Add(group);
        _wanted.Add(group.Block);
        _group = group;
        return group;
    }
}
