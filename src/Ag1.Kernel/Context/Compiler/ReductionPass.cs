using Ag1.Contracts.Events;
using Ag1.Contracts.Model;

namespace Ag1.Kernel.Context.Compiler;

/// <summary>
/// The reductions of one compile and their bookkeeping (design spec §7.12.3, §7.12.6): every change of a rung is one new ledger entry,
/// the running total follows it, and the first change to something an earlier request sent marks the compile as a rebase. Each rung of
/// the ladder stops as soon as the request is at the low-water mark. Totals are kept as the ladder goes, the markers' among them (audit
/// 2026-12-02, V12), so no step reads the whole branch again; R4 and R5 work from the newest eligible message back (X5), so the oldest
/// bytes, which are the longest prefix a provider holds, change last.
/// </summary>
internal sealed class ReductionPass
{
    private readonly Slot[] _slots;
    private readonly CompileOptions _options;
    private readonly int _before;
    private readonly Rounds _rounds;
    private readonly List<Slot> _changed = [];
    private readonly HashSet<Slot> _seen = [];
    private readonly int _lastTail;
    private readonly bool _statesOff;
    private readonly int _keptBefore;
    private int _messages;
    private int _kept;
    private int _firstChangedSlot = int.MaxValue;
    private int _firstBoundSlot = int.MaxValue;
    private int? _live;

    public ReductionPass(Slot[] slots, CompileOptions options)
    {
        _slots = slots;
        _options = options;
        Book = new MarkerBook(slots, options);
        _rounds = new Rounds(slots, options);
        _live = TailCosts.Settle(slots, Book.Initial, options);
        _lastTail = Array.FindLastIndex(slots, static slot => slot.Item is TailItem);
        _messages = slots.Sum(static slot => slot.Tokens);
        _before = _messages + Book.Tokens;
        _statesOff = options.StatesOffTarget;
        _kept = _keptBefore = _statesOff ? Kept(slots) : 0;
    }

    /// <summary>
    /// The fixed cost <c>F</c> as the ladder has left it so far: the head and the live state as the wire writes it after the projection
    /// (<see cref="CompileOptions.Live"/>), or <see cref="CompileOptions.FixedTokens"/> as given.
    /// </summary>
    public int Fixed => _options.Live is { } live && _live is { } units ? live.FixedTokens(_options.Budget, units) : _options.FixedTokens;

    /// <summary><see cref="Fixed"/> if <paramref name="leaving"/> left the projection: whole when the state the live one is written after leaves.</summary>
    public int FixedWithout(IReadOnlySet<Slot> leaving) => _lastTail >= 0 && leaving.Contains(_slots[_lastTail]) ? _options.FixedTokens : Fixed;

    /// <summary>The units of the live state as the wire writes it after the projection, as last settled; null when it is counted whole in <c>F</c>.</summary>
    public int? LiveUnits => _live;

    /// <summary>The markers as the ladder leaves them.</summary>
    public MarkerBook Book { get; }

    /// <summary>The history's tokens when the compile began.</summary>
    public int Before => _before;

    /// <summary>Whether a message an earlier request sent was changed so far.</summary>
    public bool Rebased => _firstChangedSlot < int.MaxValue;

    /// <summary>The correction that stands (V13): the anchor's while nothing that was sent changed; after a change only a correction upwards.</summary>
    public long Correction => Rebased ? Math.Max(0, _options.Correction) : _options.Correction;

    /// <summary>
    /// Whether the fixed cost, the history as the ledger left it and the anchor's correction exceed the target: pressure (§7.12.2). Where the
    /// states stand outside the target (<see cref="CompileOptions.StatesOffTarget"/>), the history without them and the live state whole
    /// are measured against it, and the whole request against <see cref="CompileOptions.Room"/>.
    /// </summary>
    public bool OverTarget => AboveTarget(TargetFixed + _before - _keptBefore + _options.Correction, Fixed + _before + _options.Correction);

    /// <summary>The estimate of the whole request as the ladder has left it so far.</summary>
    public long Total => Fixed + _messages + Book.Tokens + Correction;

    /// <summary>
    /// What of the request is measured against the target and the low-water mark: <see cref="Total"/>, or, where the states stand outside the
    /// target, the head with the live state whole, the history without the states kept in place, the markers and the correction.
    /// </summary>
    public long Counted => _statesOff ? TargetFixed + CountedMessages + Book.Tokens + Correction : Total;

    /// <summary>What of <see cref="Total"/> is not measured against the target: the states kept in place and the live state's saving.</summary>
    public long OffTarget => Total - Counted;

    /// <summary>The fixed cost as the target measures it: with the live state whole where the states stand outside the target, else <see cref="Fixed"/>.</summary>
    public int TargetFixed => _statesOff ? _options.FixedTokens : Fixed;

    /// <summary>The history's tokens without the markers, and without the states kept in place where those stand outside the target.</summary>
    public int CountedMessages => _messages - _kept;

    /// <summary>Whether <paramref name="slot"/> is a state kept in place that stands outside the target.</summary>
    public bool IsOffTarget(Slot slot) => _statesOff && slot.Item is TailItem;

    /// <summary>
    /// Whether the request is at its low-water mark; where the states stand outside the target, also the whole request at most one rewrite's
    /// step under <see cref="CompileOptions.Room"/>.
    /// </summary>
    public bool AtLowWater => !AboveLowWater(Counted, Total);

    /// <summary>Whether a request of which <paramref name="counted"/> is measured against the target and <paramref name="total"/> is the whole is above its low-water mark.</summary>
    /// <remarks>
    /// The whole request's line is the room less one rewrite's step, never below the low-water mark itself: where the room leaves less than
    /// the target and its states, the states count against the low-water mark as every other message does.
    /// </remarks>
    public bool AboveLowWater(long counted, long total) =>
        counted > _options.Budget.LowWater || (_statesOff && total > Math.Max(_options.Budget.LowWater, _options.Room - (_options.Budget.Target - _options.Budget.LowWater)));

    /// <summary>Whether a request of which <paramref name="counted"/> is measured against the target and <paramref name="total"/> is the whole is above its target.</summary>
    public bool AboveTarget(long counted, long total) => counted > _options.Budget.Target || (_statesOff && total > _options.Room);

    /// <summary>What the compile was given.</summary>
    public CompileOptions Options => _options;

    /// <summary>The slots, as the ladder left them.</summary>
    public Slot[] Slots => _slots;

    /// <summary>The messages that moved, in the order they first moved.</summary>
    public IReadOnlyList<Slot> Changed => _changed;

    /// <summary>The first admitted slot whose bytes changed, and the first one a later reasoning block is bound to.</summary>
    public (int Changed, int Bound) FirstChanges => (_firstChangedSlot, _firstBoundSlot);

    /// <summary>
    /// A result above its tool's budget is stored wherever it stands, even inside the protected window. Below pressure this touches only
    /// messages no request has sent yet, so nothing that was sent changes. Whatever its tool's budget, a result is above it when it would
    /// take more than a quarter of the target (audit 2026-12-02, V4).
    /// </summary>
    public void StoreOversized(bool pressure)
    {
        int from = pressure || _options.Canonical ? 0 : Math.Min(_options.Admitted, _slots.Length);
        for (int index = from; index < _slots.Length; index++)
        {
            // A result whose lease the compiler granted is sent whole, as the tail says (V10).
            Slot slot = _slots[index];
            if (!slot.LeaseHeld && slot.Item is ResultItem result && (ContextCompiler.Bytes(result) > result.BudgetBytes || ContextCompiler.AsWritten(slot, _options) > _options.Budget.ResultCap))
            {
                Raise(slot, Rung.ResultStub);
            }
        }
    }

    /// <summary>
    /// The results that arrived since the last request, each under its tool's threshold but together more than the request can hold (the
    /// live campaign of 2026-12-04: one answer that read eight files of 23 KB ended its turn with <c>AG1-CTX-001</c>). Only when the turn
    /// asks for it, after the ladder and any summary left the request too large to send: while it is above
    /// <see cref="CompileOptions.ArrivalLine"/>, the largest of the new results that is still whole is set aside, shown as the artifact that
    /// holds it, its size and a preview. None of them was sent, so nothing a provider holds changes; a leased one stays whole.
    /// </summary>
    public void FitArrivals()
    {
        // As the last resort (row D-P8-96) every result in view, sent or not, protected or not: none is kept whole at a size that cannot be sent.
        int from = _options.SetAsideAll ? 0 : Math.Min(_options.Admitted, _slots.Length);
        SetAsideLargest(from, Rung.ResultStub);
        if (_options.SetAsideAll)
        {
            // Stubs that still leave the request too large become one-line markers, the largest first; the artifacts keep every byte.
            SetAsideLargest(0, Rung.MetadataEvicted);
        }
    }

    /// <summary>Raises the largest result from <paramref name="from"/> on that is below <paramref name="rung"/> to it, while the request is above the line.</summary>
    private void SetAsideLargest(int from, Rung rung)
    {
        var tried = new HashSet<Slot>();
        while (Total > _options.ArrivalLine)
        {
            Slot? largest = null;
            for (int index = from; index < _slots.Length; index++)
            {
                Slot slot = _slots[index];
                if (slot is { LeaseHeld: false, Item: ResultItem result } && slot.Rung < rung && (rung > Rung.ResultStub ? slot.IsStub : ContextCompiler.Bytes(result) >= ContextCompiler.ResultStubBytes)
                    && !tried.Contains(slot) && (largest is null || slot.Tokens > largest.Tokens))
                {
                    largest = slot;
                }
            }

            if (largest is null)
            {
                return;
            }

            tried.Add(largest);
            Raise(largest, rung);
        }
    }

    /// <summary>
    /// Reduce on arrival (context pass 2B): a result large enough for its tool's threshold is shaped — its head, a map and its tail — before
    /// any request shows it, protected or not, so it never enters the view whole and nothing after it has to be rewritten for it. When a
    /// rewrite is free (<paramref name="free"/>: a cold cache or a new key), one that was sent whole is shaped too, unless it is protected.
    /// A leased result is sent whole, as its lease says.
    /// </summary>
    public void ShapeArrivals(bool free)
    {
        for (int index = 0; index < _slots.Length; index++)
        {
            Slot slot = _slots[index];
            bool arriving = index >= _options.Admitted;
            if (slot is { LeaseHeld: false, Item: ResultItem { Shaped: true } } && (arriving || (free && !slot.Protected)))
            {
                Raise(slot, Rung.ResultStub);
            }
        }
    }

    /// <summary>
    /// R1 and R2 over the messages outside the protected window, newest first, so that the first change comes as late as possible and
    /// what a provider has cached before it stays valid (§7.12.6 rule 2).
    /// </summary>
    public void StubNewestFirst(bool stopAtLowWater)
    {
        for (int index = _slots.Length - 1; index >= 0 && !(stopAtLowWater && AtLowWater); index--)
        {
            Slot slot = _slots[index];
            if (slot.Protected)
            {
                continue;
            }

            if (slot.Item is ResultItem result && ContextCompiler.Bytes(result) >= ContextCompiler.ResultStubBytes)
            {
                Raise(slot, Rung.ResultStub);
            }
            else if (slot.Item is AssistantItem answer && answer.Message.Blocks.Any(call => call is ToolCallBlock block && Projector.HasStoredPayload(answer, block)))
            {
                Raise(slot, Rung.PayloadStub);
            }
        }
    }

    /// <summary>
    /// R3: the reasoning of the answers but the latest, oldest first, as a leading run (audit 2026-12-02, V6). A reasoning block is bound to
    /// everything before it and, through a chain, to the blocks before it: blocks may leave from the front, never from the middle. So the run
    /// stops at the first answer whose reasoning must stay, a protected one or one that cannot be reduced.
    /// </summary>
    public void DropThinking()
    {
        if (_options.KeepsReasoning)
        {
            return;
        }

        int latest = Array.FindLastIndex(_slots, static slot => slot.Item is AssistantItem);
        for (int index = 0; index < latest && !AtLowWater; index++)
        {
            Slot slot = _slots[index];
            if (HasReasoning(slot) && (slot.Protected || !Raise(slot, Rung.ThinkingDropped)))
            {
                break;
            }
        }
    }

    /// <summary>
    /// §7.12.6 rule 4 (audit 2026-12-02, V6): reasoning bound to bytes that changed is void, so every answer at or after the first index this
    /// compile changed, other than by taking reasoning off the front, or a rebase journaled before it changed, loses its reasoning, protected
    /// or not: a trailing run. No answer that keeps its reasoning then follows one that lost it or changed bytes.
    /// </summary>
    public void DropReasoningAfterChanges()
    {
        if (_options.KeepsReasoning)
        {
            return;
        }

        int from = Math.Min(_options.ChangedFrom ?? int.MaxValue, _firstBoundSlot);
        for (int index = Math.Max(0, from); index < _slots.Length; index++)
        {
            if (HasReasoning(_slots[index]))
            {
                Raise(_slots[index], Rung.ThinkingDropped, force: true);
            }
        }
    }

    /// <summary>
    /// R4: stubs become one-line markers, newest first (audit 2026-12-02, X5) — first while the stubs in view take more than their own
    /// budget, down to its low water; then for as long as the request is above the low-water mark.
    /// </summary>
    public void EvictStubs()
    {
        int resident = _slots.Where(static slot => slot.IsStub && slot.Rung < Rung.MetadataEvicted).Sum(static slot => slot.Tokens);
        bool overBudget = resident > _options.Budget.StubBudget;
        for (int index = _slots.Length - 1; index >= 0; index--)
        {
            Slot slot = _slots[index];
            if (slot is not { Protected: false, IsStub: true } || slot.Rung >= Rung.MetadataEvicted)
            {
                continue;
            }

            if (!(overBudget && resident > _options.Budget.StubLowWater) && AtLowWater)
            {
                break;
            }

            int tokens = slot.Tokens;
            resident -= Raise(slot, Rung.MetadataEvicted) ? tokens : 0;
        }
    }

    /// <summary>
    /// R5: a tool round whose results are all evicted markers is removed, call and result together, newest first (X5). Each stretch of
    /// rounds pruned together gets one catalog marker of its own (V16).
    /// </summary>
    public void PruneRounds()
    {
        int index = _slots.Length - 1;
        while (index >= 0 && !AtLowWater)
        {
            if (!_rounds.Prunable(_slots[index]))
            {
                index--;
                continue;
            }

            // The prunable rounds that stand one right after the other from here back: they leave together, behind one marker, and only
            // when what they take away is more than the marker that stands for them.
            var run = new List<Slot>();
            for (Slot? answer = _slots[index]; answer is not null; answer = _rounds.Before(_rounds.Start(answer)))
            {
                run.Add(answer);
            }

            index = _rounds.Start(run[^1]) - 1;
            Slot[] round = [.. run.SelectMany(answer => _slots[_rounds.Start(answer)..(answer.Results.Max(static result => result.Index) + 1)])];
            if (run.Sum(_rounds.Saving) <= Book.StretchTokens(run.Count, round.Sum(static slot => slot.Item is ResultItem { Stored: { } stored } ? stored.Bytes : 0L)))
            {
                continue;
            }

            foreach (Slot answer in run)
            {
                if (AtLowWater)
                {
                    return;
                }

                (int first, int last) = Remove([answer, .. answer.Results], Rung.RoundPruned);
                Book.Pruned(first, last);
            }
        }
    }

    /// <summary>R6, the last rung before summarising (<see cref="SegmentArchiving"/>).</summary>
    public void ArchiveSegments() => SegmentArchiving.Apply(this);

    /// <summary>Sets the tails' costs to what the wire writes for them in the final projection, and the total with them.</summary>
    public void SettleTails(IReadOnlyList<Marker> markers)
    {
        int before = _slots.Sum(static slot => slot.Tokens);
        _live = TailCosts.Settle(_slots, markers, _options);
        _messages += _slots.Sum(static slot => slot.Tokens) - before;
        _kept = _statesOff ? Kept(_slots) : 0;
    }

    /// <summary>The tokens of the states the projection keeps in place.</summary>
    private static int Kept(Slot[] slots)
    {
        int kept = 0;
        foreach (Slot slot in slots)
        {
            kept += slot.Item is TailItem ? slot.Tokens : 0;
        }

        return kept;
    }

    /// <summary>The history's tokens without the markers, as the ladder left them.</summary>
    public int Messages => _messages;

    /// <summary>A marker that appears, moves or changes its text changes the bytes at its place, as a reduced message does.</summary>
    public void NoteMarkerChange(int place)
    {
        if (place < _options.Admitted)
        {
            _firstChangedSlot = Math.Min(_firstChangedSlot, place);
            _firstBoundSlot = Math.Min(_firstBoundSlot, place);
        }
    }

    /// <summary>Whether a slot is an answer that the projection shows with reasoning now.</summary>
    private static bool HasReasoning(Slot slot) =>
        slot is { Item: AssistantItem answer, Message: not null } && slot.Rung < Rung.ThinkingDropped && answer.Message.Blocks.Any(static block => block is ThinkingBlock or OpaqueBlock);

    /// <summary>The blocks of an answer besides its reasoning: what a reasoning block that stays is bound to.</summary>
    private static IEnumerable<AssistantBlock> Bound(ModelMessage? message) =>
        message is AssistantMessage answer ? answer.Blocks.Where(static block => block is not (ThinkingBlock or OpaqueBlock)) : [];

    /// <summary>
    /// Removes a round or a stretch from the projection as one: every message of it goes to <paramref name="rung"/>. An answer whose round is
    /// pruned or archived takes the recorded tail it was written after with it (V1): a tail stands before its answer only. Returns the
    /// first and the last index it moved.
    /// </summary>
    public (int Low, int High) Remove(Slot[] group, Rung rung)
    {
        (int low, int high) = (int.MaxValue, -1);
        foreach (Slot slot in group.Where(slot => slot.Rung < rung))
        {
            Move(slot, rung);
            (low, high) = (Math.Min(low, slot.Index), Math.Max(high, slot.Index));
            if (slot is { Item: AssistantItem, Index: > 0 } && _slots[slot.Index - 1] is { Item: TailItem } tail && tail.Rung < rung)
            {
                Move(tail, rung);
                low = Math.Min(low, tail.Index);
            }
        }

        return (low, high);
    }

    private void Move(Slot slot, Rung rung)
    {
        int tokens = slot.Tokens;
        slot.Rung = rung;
        ContextCompiler.Project(slot, _options);
        Record(slot, tokens);

        // The tail after one that left is written whole until the final projection says what it follows (V8).
        if (slot.NextTail is { Message: not null } next && _options.Wire.Tokens(next.Item, next.Message, null, _options.Budget) is var whole && whole > next.Tokens)
        {
            _messages += whole - next.Tokens;
            _kept += IsOffTarget(next) ? whole - next.Tokens : 0;
            next.Tokens = whole;
        }

        // So is the live state, when the state it was written after leaves: never counted at less than it may be sent at.
        if (slot.Index == _lastTail && _options.Live is { } live)
        {
            _live = live.Tail.Text.Length;
        }
    }

    /// <summary>
    /// Moves a message up to <paramref name="rung"/> if that is a step up, its pairs are sound, there is somewhere to point to, and the
    /// reduced form is in fact smaller, or the move is <paramref name="force"/>d because what it takes away is void. Otherwise the message
    /// stays as it is.
    /// </summary>
    private bool Raise(Slot slot, Rung rung, bool force = false)
    {
        if (slot.Rung >= rung || !slot.Paired || slot.Item is ResultItem { Stored: null } || (slot.Pinned && rung < Rung.SegmentArchived && !_options.SetAsideAll))
        {
            return false;
        }

        (Rung was, ModelMessage? message, int tokens) = (slot.Rung, slot.Message, slot.Tokens);
        slot.Rung = rung;
        ContextCompiler.Project(slot, _options);
        if (!force && slot.Tokens >= tokens)
        {
            (slot.Rung, slot.Message, slot.Tokens) = (was, message, tokens);
            return false;
        }

        // Taking reasoning off and nothing else changes no byte a later reasoning block is bound to (V6).
        Record(slot, tokens, bound: !(rung == Rung.ThinkingDropped && Bound(message).SequenceEqual(Bound(slot.Message))));
        return true;
    }

    private void Record(Slot slot, int tokensBefore, bool bound = true)
    {
        _messages += slot.Tokens - tokensBefore;
        _kept += IsOffTarget(slot) ? slot.Tokens - tokensBefore : 0;
        if (_seen.Add(slot))
        {
            _changed.Add(slot);
        }

        if (slot.Index < _options.Admitted)
        {
            _firstChangedSlot = Math.Min(_firstChangedSlot, slot.Index);
            _firstBoundSlot = bound ? Math.Min(_firstBoundSlot, slot.Index) : _firstBoundSlot;
        }
    }
}
