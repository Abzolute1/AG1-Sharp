using System.Runtime.InteropServices;
using Ag1.Contracts.Events;
using Ag1.Contracts.Model;
using Ag1.Domain.Errors;

namespace Ag1.Kernel.Context.Compiler;

/// <summary>
/// The compile function of design spec §7.12.2: from the branch, the reduction ledger and the options it
/// gives the projection of the conversation, the ledger entries it adds, and what it did. It is a pure
/// function: it reads no clock, no file and no network, and equal inputs give byte-equal output (CV-5).
/// </summary>
/// <remarks>
/// Below pressure nothing that an earlier request sent is changed (CV-1). Under pressure, messages outside the
/// protected window are reduced, newest first, until the low-water mark is reached; a message whose call and
/// result identities are not sound is never reduced (CV-3); and what cannot be brought under the target is
/// reported as over-target, never cut (CV-4). Every step is linear in the branch (audit 2026-12-02, V12): calls
/// are found by their id, and the markers are kept as the ladder goes.
/// </remarks>
internal static class ContextCompiler
{
    /// <summary>A tool result of at least this many bytes may be replaced by a stub (R1).</summary>
    public const int ResultStubBytes = 1_024;

    /// <summary>The arguments of a completed <c>write</c> or <c>edit</c> call of at least this many bytes may be replaced by a reference (R2).</summary>
    public const int PayloadStubBytes = 2_048;

    private const int ProtectedAssistantTurns = 3;

    public static CompileResult Compile(IReadOnlyList<BranchItem> branch, IReadOnlyDictionary<long, Rung> ledger, CompileOptions options)
    {
        Slot[] slots = Load(branch, ledger, options, out int results);
        var pass = new ReductionPass(slots, options);

        // Within a turn the scheduler allows no rewrite (context pass 2B): over its target, the view is sent as it is and only grows.
        bool pressure = pass.OverTarget && options.Permit != Working.RewritePermit.AppendOnly;
        bool free = options.Canonical || options.Permit == Working.RewritePermit.Cold;
        // Rounds and segments are the only consumers of the links. Keep validating every
        // pair, but allocate the per-answer result lists only when those passes can run.
        Dictionary<string, Pair> callers = MarkPairs(slots, results, linkResults: pressure || options.SetAsideAll);
        int leased = Protect(slots, pressure, options, callers);
        SkillPins.Mark(slots, options);
        pass.ShapeArrivals(free);
        pass.StoreOversized(pressure);
        if (pressure || free)
        {
            pass.StubNewestFirst(stopAtLowWater: !free);
        }

        if (pressure)
        {
            // The ladder, each rung only as far as the low-water mark needs it (§7.12.3).
            pass.DropThinking();
            pass.EvictStubs();
            pass.PruneRounds();
            pass.ArchiveSegments();
        }

        // What arrived since the last request and still does not fit is set aside, largest first: it was never sent (2026-12-04).
        pass.FitArrivals();
        return PassResult.Of(pass, options, leased);
    }

    /// <summary>Reads the branch at the rungs the ledger gives, after checking that it is one the compiler takes.</summary>
    private static Slot[] Load(IReadOnlyList<BranchItem> branch, IReadOnlyDictionary<long, Rung> ledger, CompileOptions options, out int results)
    {
        if (branch.Count > ContextBudget.MaxMessages)
        {
            throw new Ag1Exception(ErrorCodes.ContextTooLarge, $"A conversation of {branch.Count} messages is more than one request can be compiled from ({ContextBudget.MaxMessages}).");
        }

        results = 0;
        var slots = new Slot[branch.Count];
        long bytes = 0;
        Slot? lastTail = null;
        for (int index = 0; index < branch.Count; index++)
        {
            BranchItem item = branch[index];
            if (index > 0 && item.Seq <= branch[index - 1].Seq)
            {
                throw new Ag1Exception(ErrorCodes.ContextBranchInvalid, "The messages of a branch are in the order of their sequence numbers.");
            }

            var slot = new Slot(index, item, ledger.GetValueOrDefault(item.Seq, Rung.Verbatim));
            if (item is ResultItem)
            {
                results++;
            }
            else if (item is TailItem)
            {
                // A tail is written after the one before it in the same user turn (V8).
                slot.PreviousTail = lastTail;
                lastTail?.NextTail = slot;
                lastTail = slot;
            }
            else if (item is UserItem { IsUpdate: false })
            {
                lastTail = null;
            }

            bytes += (long)Project(slot, options) * sizeof(char);
            slot.InitialMessage = slot.Message;
            slot.InitialTokens = slot.Tokens;
            slots[index] = slot;
        }

        return bytes <= ContextBudget.MaxBytes
            ? slots
            : throw new Ag1Exception(ErrorCodes.ContextTooLarge, $"A conversation of {bytes} bytes is more than one request can be compiled from ({ContextBudget.MaxBytes}).");
    }

    /// <summary>
    /// Sets what a slot projects to at its rung and what that costs on the request's wire; returns its size in UTF-16 code units. A tail is
    /// costed as if it were the first of its turn: the walk over the projection settles what it follows.
    /// </summary>
    public static int Project(Slot slot, CompileOptions options)
    {
        Projected projected = Projection(slot.Item, slot.Rung, options);
        slot.Message = projected.Message;
        slot.Tokens = options.Wire.Tokens(slot.Item, projected.Message, null, options.Budget);
        return projected.Units;
    }

    /// <summary>
    /// Price a stub without materializing an envelope that may leave the view immediately. Only the
    /// built-in renderer has this known wording. A recorded form always wins, as does a wire that
    /// needs the content to count digits. Preserve the exact body unless it can be reconstructed.
    /// </summary>
    public static bool TryMeasure(BranchItem item, Rung rung, CompileOptions options, ref char[]? scratch, out int cost, out string? body)
    {
        if (item is ResultItem { Stored: { } stored } result
            && rung is Rung.ResultStub or Rung.MetadataEvicted
            && options.Forms is FormRenderer && !options.Budget.SmallLocalWindow
            && options.Store?.Has(result.Seq, rung) != true)
        {
            cost = options.Budget.EstimateTokens(Projector.MeasureResult(result, stored, rung, options.Boundary, scratch ??= new char[StubText.ReadBuffer], out body));
            return true;
        }

        cost = 0;
        body = null;
        return false;
    }

    /// <summary>Commit the deferred result if and when a later stage actually needs its message.</summary>
    public static ModelMessage? Materialize(ResultItem item, Rung rung, string? body, CompileOptions options)
    {
        if (body is null)
        {
            return Projection(item, rung, options).Message;
        }

        ToolResultMessage result = Projector.WrapResult(item, body, options.Boundary);
        return options.Store?.Add(item.Seq, rung, Projected.Reduced(result)).Message ?? result;
    }

    /// <summary>The form of a message at a rung: the one that exists when the options carry the session's forms, a new one otherwise.</summary>
    public static Projected Projection(BranchItem item, Rung rung, CompileOptions options) =>
        options.Store?.Get(item, rung, options.Forms, options.Boundary) ?? new Projected(options.Forms.Reduce(item, rung, options.Boundary));

    /// <summary>
    /// A result may be reduced only when exactly one call has its id and it is the only result for that id; a call's arguments only when
    /// the call has exactly one result. Anything else is left exactly as it is. Returns the answer that holds each call id, the first.
    /// </summary>
    internal static Dictionary<string, Pair> MarkPairs(Slot[] slots, int results, bool linkResults)
    {
        // A well-formed history has one result per call. Size for the actual number of
        // results and index each id once. Both duplicate and missing mates remain verbatim.
        var pairs = new Dictionary<string, Pair>(results, StringComparer.Ordinal);
        foreach (Slot slot in slots)
        {
            slot.Paired = true;
            if (slot.Item is AssistantItem assistant)
            {
                IReadOnlyList<AssistantBlock> blocks = assistant.Message.Blocks;
                for (int index = 0; index < blocks.Count; index++)
                {
                    if (blocks[index] is ToolCallBlock call)
                    {
                        ref Pair pair = ref CollectionsMarshal.GetValueRefOrAddDefault(pairs, call.Id, out _);
                        if (pair.Caller != 0)
                        {
                            slot.Paired = false;
                            pair.Duplicate = true;
                        }
                        else
                        {
                            pair.Caller = slot.Index + 1;
                        }
                    }
                }
            }
            else if (slot.Item is ResultItem result)
            {
                ref Pair pair = ref CollectionsMarshal.GetValueRefOrAddDefault(pairs, result.CallId, out _);
                if (pair.Result != 0)
                {
                    slot.Paired = false;
                    pair.Duplicate = true;
                }
                else
                {
                    pair.Result = slot.Index + 1;
                }
            }
        }

        // Never turn a failed answer back on when another of its calls is valid.
        foreach (Pair pair in pairs.Values)
        {
            if (pair.Duplicate || pair.Caller == 0 || pair.Result == 0)
            {
                if (pair.Caller != 0)
                {
                    slots[pair.Caller - 1].Paired = false;
                }

                if (pair.Result != 0)
                {
                    slots[pair.Result - 1].Paired = false;
                }
            }
        }

        if (linkResults)
        {
            // The result order in the branch can differ from the order of the calls.
            foreach (Slot slot in slots)
            {
                if (slot is { Paired: true, Item: ResultItem result })
                {
                    Slot answer = slots[pairs[result.CallId].Caller - 1];
                    if (answer.Paired && answer.Index < slot.Index)
                    {
                        answer.Results.Add(slot);
                    }
                }
            }
        }

        return pairs;
    }

    // One-based positions keep the default entry empty without storing references into the branch.
    internal struct Pair
    {
        public int Caller { get; set; }

        public int Result { get; set; }

        public bool Duplicate { get; set; }
    }

    /// <summary>
    /// Marks the protected window (§7.12.2) and the leased results with their calls, newest first, while they
    /// fit the lease budget. Returns the tokens the leases keep protected beyond the window.
    /// </summary>
    private static int Protect(Slot[] slots, bool pressure, CompileOptions options, Dictionary<string, Pair> callers)
    {
        int lastUser = Array.FindLastIndex(slots, static slot => slot.Item is UserItem { IsUpdate: false });
        // Find only the last protected answers. Below pressure these are the answers before
        // the last prompt, and under pressure the answers at the end of the entire branch.
        int from = Math.Max(lastUser, 0);
        int remaining = ProtectedAssistantTurns;
        for (int at = (pressure ? slots.Length : lastUser) - 1; at >= 0 && remaining > 0; at--)
        {
            if (slots[at].Item is AssistantItem)
            {
                from = at;
                remaining--;
            }
        }

        from = pressure ? from : Math.Min(from, Math.Max(lastUser, 0));
        foreach (Slot slot in slots)
        {
            slot.Protected = slot.Index >= from || (slot.Index >= lastUser && slot.Item is UserItem);
        }

        // A lease the window already protects costs nothing; one that does not fit what is left of the budget
        // is passed over, and an older, smaller one may still fit. A lease is charged what its result and its
        // call cost as they were written, whatever rung they are at now: which leases hold is then decided by
        // the conversation alone, and compiling again with the ledger of this compile decides the same.
        int leased = 0;
        for (int index = slots.Length - 1; index >= 0; index--)
        {
            if (slots[index] is not { Protected: false, Item: ResultItem { Leased: true } leasedResult } result)
            {
                continue;
            }

            int position = callers[leasedResult.CallId].Caller;
            Slot? call = position == 0 ? null : slots[position - 1];
            int cost = AsWritten(result, options) + (call is { Protected: false } ? AsWritten(call, options) : 0);
            if (leased + cost > options.Budget.LeaseBudget)
            {
                continue;
            }

            leased += cost;
            result.Protected = true;
            result.LeaseHeld = true;
            call?.Protected = true;
        }

        return leased;
    }

    /// <summary>The estimated tokens of a message as it was written, on the request's wire.</summary>
    public static int AsWritten(Slot slot, CompileOptions options) =>
        slot.InitialRung == Rung.Verbatim
            ? slot.InitialTokens
            : options.Wire.Tokens(slot.Item, Projection(slot.Item, Rung.Verbatim, options).Message, null, options.Budget);

    /// <summary>
    /// The UTF-8 size of a result's text: what the thresholds of R1 are measured in. A result with a picture counts as at least the
    /// threshold, so that its picture, which costs far more than its words, can be set aside like any large result (row D-P8-106).
    /// </summary>
    public static int Bytes(ResultItem result) =>
        result.Message.Images is { Count: > 0 } ? Math.Max(result.ContentBytes, ResultStubBytes) : result.ContentBytes;
}
