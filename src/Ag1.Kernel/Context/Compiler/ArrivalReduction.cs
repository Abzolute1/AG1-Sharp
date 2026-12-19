using Ag1.Contracts.Events;
using Ag1.Contracts.Model;

namespace Ag1.Kernel.Context.Compiler;

/// <summary>Fits new tool results and stored payloads while preserving the admitted prefix and active leases.</summary>
internal static class ArrivalReduction
{
    /// <summary>
    /// A result above its tool's budget is stored wherever it stands, even inside the protected window. Below pressure this touches only
    /// messages no request has sent yet, so nothing that was sent changes. Whatever its tool's budget, a result is above it when it would
    /// take more than a quarter of the target (audit 2026-12-02, V4).
    /// </summary>
    public static void StoreOversized(this ReductionPass pass, bool pressure)
    {
        int from = pressure || pass.Options.Canonical ? 0 : Math.Min(pass.Options.Admitted, pass.Slots.Length);
        for (int index = from; index < pass.Slots.Length; index++)
        {
            // A result whose lease the compiler granted is sent whole, as the tail says (V10).
            Slot slot = pass.Slots[index];
            if (!slot.LeaseHeld && slot.Item is ResultItem result && (ContextCompiler.Bytes(result) > result.BudgetBytes || ContextCompiler.AsWritten(slot, pass.Options) > pass.Options.Budget.ResultCap))
            {
                pass.Raise(slot, Rung.ResultStub);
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
    public static void FitArrivals(this ReductionPass pass)
    {
        // As the last resort (row D-P8-96) every result in view, sent or not, protected or not: none is kept whole at a size that cannot be sent.
        MakeRoomForRetrieval(pass);
        int from = pass.Options.SetAsideAll ? 0 : Math.Min(pass.Options.Admitted, pass.Slots.Length);
        SetAsideLargest(pass, from, Rung.ResultStub);
        if (pass.Options.SetAsideAll)
        {
            // A short result can cost less than a preview but more than a marker. Include those
            // results in this last pass too. Raise still requires a saving and a stored artifact.
            SetAsideLargest(pass, 0, Rung.MetadataEvicted);
            if (pass.Total > pass.Options.ArrivalLine && pass.Options.Budget.SmallLocalWindow
                && pass.Options.Permit != Working.RewritePermit.AppendOnly)
            {
                new Rounds(pass.Slots, pass.Options).MakeRoomForLatest(pass);
            }
        }
    }

    /// <summary>
    /// In a permitted rewrite shorten previews the model has seen before making it
    /// request the search or page it just asked for a second time.
    /// Keep the original artifact handles, call pairs, leases and skill pins.
    /// </summary>
    private static void MakeRoomForRetrieval(ReductionPass pass)
    {
        int admitted = Math.Min(pass.Options.Admitted, pass.Slots.Length);
        if (pass.Total <= pass.Options.ArrivalLine || !pass.Options.Budget.SmallLocalWindow
            || pass.Options.Permit == Working.RewritePermit.AppendOnly || admitted == 0
            || !pass.Slots.Skip(admitted).Any(static slot => slot is
            { Rung: Rung.Verbatim, Item: ResultItem { Tool: "artifact" or "grep", Stored: not null } }))
        {
            return;
        }

        // Newest first to preserve as much of the prefix as possible.
        for (int index = admitted - 1; index >= 0 && pass.Total > pass.Options.ArrivalLine; index--)
        {
            Slot prior = pass.Slots[index];
            if (prior is { LeaseHeld: false, Pinned: false, Rung: Rung.ResultStub, Item: ResultItem { Leased: false } })
            {
                pass.Raise(prior, Rung.MetadataEvicted);
            }
        }

        // If only handles remain, trade an earlier whole search or page for a preview.
        for (int index = admitted - 1; index >= 0 && pass.Total > pass.Options.ArrivalLine; index--)
        {
            Slot prior = pass.Slots[index];
            if (prior is
                {
                    LeaseHeld: false, Pinned: false, Rung: Rung.Verbatim,
                    Item: ResultItem { Tool: "artifact" or "grep", Leased: false } result
                }
                && ContextCompiler.Bytes(result) >= ContextCompiler.ResultStubBytes)
            {
                pass.Raise(prior, Rung.ResultStub);
            }
        }
    }

    /// <summary>Raises the largest result from <paramref name="from"/> on that is below <paramref name="rung"/> to it, while the request is above the line.</summary>
    private static void SetAsideLargest(ReductionPass pass, int from, Rung rung)
    {
        if (pass.Total <= pass.Options.ArrivalLine)
        {
            return;
        }

        // Raising a result changes only its own token cost. Sort once, stably, instead of scanning
        // every result again for each eviction. Equal costs keep the earlier message first.
        IEnumerable<Slot> candidates = pass.Slots.Skip(from).Where(slot =>
            slot is { LeaseHeld: false, Item: ResultItem result } && slot.Rung < rung
            && (rung > Rung.ResultStub ? result.Stored is not null : ContextCompiler.Bytes(result) >= ContextCompiler.ResultStubBytes));
        foreach (Slot slot in candidates.OrderByDescending(static slot => slot.Tokens))
        {
            pass.Raise(slot, rung);
            if (pass.Total <= pass.Options.ArrivalLine)
            {
                break;
            }
        }
    }

    /// <summary>
    /// Reduce on arrival (context pass 2B): a result large enough for its tool's threshold is shaped — its head, a map and its tail — before
    /// any request shows it, protected or not, so it never enters the view whole and nothing after it has to be rewritten for it. When a
    /// rewrite is free (<paramref name="free"/>: a cold cache or a new key), one that was sent whole is shaped too, unless it is protected.
    /// A leased result is sent whole, as its lease says.
    /// </summary>
    public static void ShapeArrivals(this ReductionPass pass, bool free)
    {
        for (int index = 0; index < pass.Slots.Length; index++)
        {
            Slot slot = pass.Slots[index];
            bool arriving = index >= pass.Options.Admitted;
            if (slot is { LeaseHeld: false, Item: ResultItem { Shaped: true } } && (arriving || (free && !slot.Protected)))
            {
                pass.Raise(slot, Rung.ResultStub);
            }
        }
    }

    /// <summary>
    /// R1 and R2 over the messages outside the protected window, newest first, so that the first change comes as late as possible and
    /// what a provider has cached before it stays valid (§7.12.6 rule 2).
    /// </summary>
    public static void StubNewestFirst(this ReductionPass pass, bool stopAtLowWater)
    {
        for (int index = pass.Slots.Length - 1; index >= 0 && !(stopAtLowWater && pass.AtLowWater); index--)
        {
            Slot slot = pass.Slots[index];
            if (slot.Protected)
            {
                continue;
            }

            if (slot.Item is ResultItem result && ContextCompiler.Bytes(result) >= ContextCompiler.ResultStubBytes)
            {
                pass.Raise(slot, Rung.ResultStub);
            }
            else if (slot.Item is AssistantItem { Payloads.Count: > 0 } answer && HasLargePayload(answer))
            {
                pass.Raise(slot, Rung.PayloadStub);
            }
        }
    }

    private static bool HasLargePayload(AssistantItem answer)
    {
        foreach (AssistantBlock block in answer.Message.Blocks)
        {
            if (block is ToolCallBlock call && Projector.HasStoredPayload(answer, call))
            {
                return true;
            }
        }

        return false;
    }
}
