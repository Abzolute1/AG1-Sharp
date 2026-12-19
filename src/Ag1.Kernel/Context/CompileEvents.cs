using Ag1.Contracts.Events;
using Ag1.Domain.Ids;
using Ag1.Domain.Primitives;
using Ag1.Kernel.Context.Compiler;
using Ag1.Kernel.Context.Working;
using Ag1.Kernel.Sessions;

namespace Ag1.Kernel.Context;

/// <summary>
/// What the journal must hold of a compile before its request is sent (design spec §7.12.2): the rebase when the compile is one — with
/// the scheduler's decision, what it cost the provider's cache and what it saved (context pass 2B) — the archives its markers name, and
/// the new ledger entries, each with the digest of the stored form that now stands in its message's place.
/// </summary>
internal sealed class CompileEvents(List<BranchItem> branch, FormStore store, IFormRenderer renderer, string boundary, SessionRecord record)
{
    /// <summary>The events of <paramref name="result"/>; <paramref name="rekeyed"/> is the reason of a changed key, null when the key stands.</summary>
    public List<EventPayload> Changes(TurnId turn, int number, CompileResult result, RebaseReason? rekeyed, Sha256Digest key, RewritePlan? plan, PendingRecords pending)
    {
        var events = new List<EventPayload>();
        CompileStats stats = result.Stats;
        if (rekeyed is { } reason)
        {
            // The head changed with the key, so no message of the earlier projection stands unchanged.
            events.Add(new ContextRebased(turn, number, reason, 0, stats.TokensBefore, stats.TokensAfter, key));
        }
        else if (stats.Rebase)
        {
            events.Add(new ContextRebased(turn, number, RebaseReason.Pressure, stats.FirstChangedIndex, stats.TokensBefore, stats.TokensAfter, Rewrite: Rewrite(plan, stats)));
        }

        // The archives the markers made now name (X4), recorded before anything that refers to them.
        events.AddRange(Archive.Records(result.Markers.Select(static marker => marker.Archive).OfType<Archive>(), record.Shelf, turn, pending));
        int remaining = result.Reductions.Count;
        int index = 0;
        ReducedMessage[] entries = new ReducedMessage[Math.Min(remaining, ContextReduced.MaxEntries)];
        foreach (LedgerEntry entry in InOrder(result.Reductions))
        {
            entries[index++] = Describe(entry, pending);
            if (index == entries.Length)
            {
                events.Add(new ContextReduced(turn, number, entries));
                remaining -= index;
                entries = remaining == 0 ? [] : new ReducedMessage[Math.Min(remaining, ContextReduced.MaxEntries)];
                index = 0;
            }
        }

        return events;
    }

    /// <summary>
    /// The pass reports a slot once, at its final rung, in order of first change. A large rebase
    /// changes most slots. Use the same contiguous sequence numbers as Describe to journal those
    /// changes in branch order in a single scan. A small edit only needs to sort its own entries.
    /// </summary>
    private IEnumerable<LedgerEntry> InOrder(IReadOnlyList<LedgerEntry> entries)
    {
        if (entries.Count == 0 || entries.Count * 4 < branch.Count)
        {
            return entries.OrderBy(static entry => entry.Seq);
        }

        var bySlot = new LedgerEntry?[branch.Count];
        long start = branch[0].Seq;
        foreach (LedgerEntry entry in entries)
        {
            bySlot[checked((int)(entry.Seq - start))] = entry;
        }

        return bySlot.OfType<LedgerEntry>();
    }

    /// <summary>
    /// The scheduler's decision as the rebase records it: what for, the tokens the provider reads again uncached, the tokens saved, and
    /// whether the view came down to its low-water mark, as the mark measures it (<see cref="CompileStats.TargetTokens"/>); null for a rebase no
    /// scheduler decided.
    /// </summary>
    public static RewriteReport? Rewrite(RewritePlan? plan, CompileStats stats) =>
        plan is { Trigger: not RewriteTrigger.None and var trigger }
            ? new RewriteReport(trigger, stats.CacheLostTokens, Math.Max(0, stats.TokensBefore - stats.TokensAfter), stats.TargetTokens <= stats.LowWater, plan.IdleSeconds)
            : null;

    /// <summary>A ledger entry as it is journaled: with the digest of the stored form that now stands in the message's place and the artifact that holds what was taken out.</summary>
    private ReducedMessage Describe(LedgerEntry entry, PendingRecords pending)
    {
        BranchItem item = branch[(int)(entry.Seq - branch[0].Seq)];
        Projected form = store.Get(item, entry.Rung, renderer, boundary);
        pending.Add(form);
        return new ReducedMessage(
            entry.Seq,
            entry.Rung,
            form.Message is null ? null : form.Encoded.Digest,
            item is ResultItem { Stored: { } stored } ? ArtifactId.Parse(stored.ArtifactId) : null);
    }
}
