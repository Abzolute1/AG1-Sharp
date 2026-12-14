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
        var groups = new List<Slot[]>();
        (long planned, long plannedTotal) = (pass.Counted, pass.Total);
        int lastUser = Array.FindLastIndex(slots, static slot => slot.Item is UserItem);
        for (int start = 0; start < lastUser && pass.AboveLowWater(planned, plannedTotal);)
        {
            int end = Array.FindIndex(slots, start + 1, static slot => slot.Item is UserItem);
            Plan(slots[start..end]);
            start = end;
        }

        for (int index = Math.Max(lastUser, 0); index < slots.Length && pass.AboveLowWater(planned, plannedTotal); index++)
        {
            if (slots[index] is { Item: AssistantItem, Results.Count: > 0 } answer && answer.Rung < Rung.SegmentArchived)
            {
                Plan([.. index > 0 && slots[index - 1].Item is TailItem ? [slots[index - 1]] : Array.Empty<Slot>(), answer, .. answer.Results]);
            }
        }

        if (groups.Count == 0)
        {
            return;
        }

        var archived = new HashSet<Slot>(groups.SelectMany(static group => group).Where(static slot => slot.Rung < Rung.SegmentArchived));
        int custody = pass.Book.CustodyTokens(Markers.Stretches(slots, slot => archived.Contains(slot) ? Rung.SegmentArchived : slot.Rung));
        long rest = pass.Book.TokensIf(archived, custody) + Math.Max(0, options.Correction) + SkillPins.CostIf(slots, options, slot => archived.Contains(slot) || slot.Rung >= Rung.SegmentArchived) - SkillPins.CostIf(slots, options, static slot => slot.Rung >= Rung.SegmentArchived);
        long after = pass.FixedWithout(archived) + pass.Messages - archived.Sum(static slot => slot.Tokens) + rest;
        long counted = options.StatesOffTarget ? pass.TargetFixed + pass.CountedMessages - archived.Where(slot => !pass.IsOffTarget(slot)).Sum(static slot => slot.Tokens) + rest : after;
        if (pass.AboveTarget(counted, after))
        {
            return;
        }

        pass.Book.Archived(archived, custody);
        foreach (Slot[] group in groups)
        {
            pass.Remove(group, Rung.SegmentArchived);
        }

        void Plan(Slot[] group)
        {
            if (Array.TrueForAll(group, Archivable))
            {
                groups.Add(group);
                Slot[] leaving = [.. group.Where(static slot => slot.Rung < Rung.SegmentArchived)];
                plannedTotal -= leaving.Sum(static slot => slot.Tokens);
                planned -= leaving.Where(slot => !pass.IsOffTarget(slot)).Sum(static slot => slot.Tokens);
            }
        }
    }

    /// <summary>
    /// Whether a message may leave in an archive: not protected and soundly paired. A small result that has no artifact of its own may
    /// (context pass 2B): the archive holds every message as it was last sent, so it is read back from there (X4, CV-2).
    /// </summary>
    private static bool Archivable(Slot slot) => slot is { Protected: false, Paired: true };
}
