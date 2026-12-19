using Ag1.Contracts.Events;

namespace Ag1.Kernel.Context.Compiler;

/// <summary>R6 of the ladder (design spec §7.12.3), over a <see cref="ReductionPass"/>.</summary>
internal static class SegmentArchiving
{
    /// <summary>
    /// R6, the last rung before summarising: whole closed turns, oldest first; then the closed tool rounds of the current turn. One custody
    /// marker names the archive of what was archived. A stretch that holds a call without its result or a protected message is never
    /// archived. As in the reference (X4), nothing is archived unless archiving brings the request under its
    /// target: a custody marker that cannot help is churn.
    /// </summary>
    public static void Apply(ReductionPass pass)
    {
        Slot[] slots = pass.Slots;
        CompileOptions options = pass.Options;
        if (pass.AtLowWater)
        {
            return;
        }

        // Planned down to the low-water mark as the ladder measures it: where the states stand outside the target (CompileOptions.StatesOffTarget),
        // the history without them, and the whole request against the room the window leaves.
        // Every candidate belongs to this pass. A bitmap by position also deduplicates
        // a preceding state which would be taken with more than one candidate.
        var archived = new bool[slots.Length];
        int count = 0;
        long removed = 0;
        long charged = 0;
        (long planned, long plannedTotal) = (pass.Counted, pass.Total);
        int lastUser = Array.FindLastIndex(slots, static slot => slot.Item is UserItem { IsUpdate: false });
        for (int start = 0; start < lastUser && pass.AboveLowWater(planned, plannedTotal);)
        {
            int end = Array.FindIndex(slots, start + 1, static slot => slot.Item is UserItem { IsUpdate: false });
            Plan(slots.AsSpan(start, end - start));
            start = end;
        }

        for (int index = Math.Max(lastUser, 0); index < slots.Length && pass.AboveLowWater(planned, plannedTotal); index++)
        {
            if (slots[index] is { Item: AssistantItem, HasResults: true } answer && answer.Rung < Rung.SegmentArchived)
            {
                Plan([.. index > 0 && slots[index - 1].Item is TailItem ? [slots[index - 1]] : Array.Empty<Slot>(), answer, .. answer.Results]);
            }
        }

        if (count == 0)
        {
            return;
        }

        int custody = pass.Book.CustodyTokens(Markers.Stretches(slots, slot => archived[slot.Index] ? Rung.SegmentArchived : slot.Rung));
        int markerTokens = pass.Book.TokensIf(archived, custody);
        long rest = markerTokens + Math.Max(0, options.Correction) + SkillPins.CostIf(slots, options, slot => archived[slot.Index] || slot.Rung >= Rung.SegmentArchived) - SkillPins.CostIf(slots, options, static slot => slot.Rung >= Rung.SegmentArchived);
        long after = pass.FixedWithout(archived) + pass.Messages - removed + rest;
        long counted = options.StatesOffTarget ? pass.TargetFixed + pass.CountedMessages - charged + rest : after;
        if (pass.AboveTarget(counted, after))
        {
            return;
        }

        Slot[] group = Selection(slots, archived, count);
        pass.Book.Archived(group, markerTokens);
        pass.Remove(group, Rung.SegmentArchived);

        void Plan(ReadOnlySpan<Slot> group)
        {
            foreach (Slot slot in group)
            {
                if (!Archivable(slot))
                {
                    return;
                }
            }

            foreach (Slot slot in group)
            {
                if (slot.Rung < Rung.SegmentArchived && !archived[slot.Index])
                {
                    archived[slot.Index] = true;
                    count++;
                    removed += slot.Tokens;
                    plannedTotal -= slot.Tokens;
                    if (!pass.IsOffTarget(slot))
                    {
                        charged += slot.Tokens;
                        planned -= slot.Tokens;
                    }
                }
            }
        }
    }

    private static Slot[] Selection(Slot[] slots, bool[] archived, int count)
    {
        var group = new Slot[count];
        int at = 0;
        foreach (Slot slot in slots)
        {
            if (archived[slot.Index])
            {
                group[at++] = slot;
            }
        }

        return group;
    }

    /// <summary>
    /// Whether a message may leave in an archive: not protected and soundly paired. A small result that has no artifact of its own may
    /// (context pass 2B): the archive holds every message as it was last sent, so it is read back from there (X4, CV-2).
    /// </summary>
    private static bool Archivable(Slot slot) => slot is { Protected: false, Paired: true };
}
