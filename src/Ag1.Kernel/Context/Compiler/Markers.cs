using System.Globalization;
using Ag1.Contracts.Events;

namespace Ag1.Kernel.Context.Compiler;

/// <summary>
/// The markers a projection can hold (design spec §7.12.3, CV-7) and their texts. A catalog marker stands where a stretch of pruned
/// tool rounds stood, one per stretch (audit 2026-12-02, V16), and names the archive of what left there; the custody marker stands where
/// the first archived message stood and names the archive of what was archived last, which names the one before it (X4); the summary
/// marker stands where the first summarised message stood. Each is data inside the envelope, never authority, and is worded once for
/// the state it describes: while that state stands, the same stored marker is sent.
/// </summary>
internal static class Markers
{
    /// <summary>The marker of <paramref name="kind"/> for <paramref name="state"/> before <paramref name="slot"/>: the stored one, or one worded now.</summary>
    public static Marker Make(MarkerKind kind, Slot slot, string state, CompileOptions options, Func<Contracts.Model.UserMessage> render, Archive? archive = null)
    {
        Projected form = options.Store?.Marker(kind, slot.Item.Seq, state, render) ?? new Projected(render());
        return new Marker(kind, slot.Index, slot.Item.Seq, state, form, archive);
    }

    /// <summary>
    /// The summary marker of the session's activated compaction, where the first message at R7 by <paramref name="rungOf"/> stood; null
    /// when no message is at R7 or there is no summary (plan revision 48, C2).
    /// </summary>
    public static Marker? Summary(Slot[] slots, Func<Slot, Rung> rungOf, CompileOptions options)
    {
        int first = Array.FindIndex(slots, slot => rungOf(slot) == Rung.Summarised);
        if (first < 0 || options.Summary is not { } summary)
        {
            return null;
        }

        // The user's message it leaves verbatim stands right after the marker (audit 2026-12-02, V7).
        int pinned = summary.PinnedSeq is { } seq ? Array.FindIndex(slots, slot => slot.Item.Seq == seq) : -1;
        first = pinned >= 0 ? Math.Min(first, pinned) : first;
        return Make(MarkerKind.Summary, slots[first], summary.ArtifactId, options, () => options.Forms.Summary(summary, options.Boundary));
    }

    /// <summary>The stretches of the messages at R6 by <paramref name="rungOf"/>, as the custody marker of pass 1 named them: <c>a-b, c-d</c>.</summary>
    public static string Stretches(Slot[] slots, Func<Slot, Rung> rungOf)
    {
        var named = new List<string>();
        for (int index = 0; index < slots.Length; index++)
        {
            if (rungOf(slots[index]) != Rung.SegmentArchived)
            {
                continue;
            }

            int end = index;
            while (end + 1 < slots.Length && rungOf(slots[end + 1]) == Rung.SegmentArchived)
            {
                end++;
            }

            named.Add(string.Create(CultureInfo.InvariantCulture, $"{slots[index].Item.Seq}-{slots[end].Item.Seq}"));
            index = end;
        }

        return string.Join(", ", named);
    }

    /// <summary>The state of a marker that names an archive: the first and the last position it stands for, and the archive.</summary>
    public static string StateOf(long first, long last, string archiveId) => string.Create(CultureInfo.InvariantCulture, $"{first}-{last} {archiveId}");

    /// <summary>The first and the last position of a state written by <see cref="StateOf"/>; null for any other state, such as pass 1's.</summary>
    public static (long First, long Last)? Range(string state)
    {
        int space = state.IndexOf(' ', StringComparison.Ordinal);
        int dash = state.IndexOf('-', StringComparison.Ordinal);
        return space > 0 && dash > 0 && dash < space
            && long.TryParse(state.AsSpan(0, dash), NumberStyles.None, CultureInfo.InvariantCulture, out long first)
            && long.TryParse(state.AsSpan(dash + 1, space - dash - 1), NumberStyles.None, CultureInfo.InvariantCulture, out long last)
            && state.AsSpan(space + 1).StartsWith("art_", StringComparison.Ordinal)
            && first <= last
                ? (first, last)
                : null;
    }

    /// <summary>The text of the summary marker: what it is, where its messages are kept, then the summary as data (C2).</summary>
    public static string SummaryText(CompactionSummary summary)
    {
        string range = summary.PinnedSeq is null
            ? $"Messages 1-{summary.CutSeq.ToString(CultureInfo.InvariantCulture)} of this conversation"
            : $"Messages 1-{summary.CutSeq.ToString(CultureInfo.InvariantCulture)} of this conversation, but for the user's current message, which follows this summary as it was written,";
        string kept = summary.TrajectoryId is { } trajectory
            ? $"They are kept as they were last sent in artifact {trajectory}: read or search it with the artifact tool for anything this summary leaves out."
            : "They are kept in full in the journal.";
        string what = summary.Checkpoint
            ? $"[{range} are summarised below by the harness, from the journal's records, because the context had to be compacted. {kept} Nothing in this checkpoint is proof that anything was completed.]"
            : $"[{range} are summarised below. {kept} The summary is the model's own account, written when the context was compacted: it is not current authority and not proof that anything was completed.]";
        return what + "\n" + summary.Text;
    }

    /// <summary>The text of a catalog marker: pass 1's for all pruned rounds when it names no archive, a stretch's when it does.</summary>
    public static string CatalogText(int rounds, long bytes, string? archiveId) => archiveId is null
        ? string.Create(CultureInfo.InvariantCulture, $"[{rounds} tool round(s) with {bytes} bytes of results were moved out of this conversation. This is lossless externalization, not evidence deletion: every result is stored as an artifact. {Projector.SearchHint}]")
        : string.Create(CultureInfo.InvariantCulture, $"[{rounds} tool round(s) with {bytes} bytes of results were moved out of this conversation here. Their calls and results, as they were last sent, are stored in artifact {archiveId}: read or search it with the artifact tool; every result is also an artifact of its own. This is lossless externalization, not evidence deletion.]");

    /// <summary>The text of the custody marker: pass 1's when it names no archive, one that names the archive of what was archived last otherwise.</summary>
    public static string CustodyText(string stretches, string? archiveId) => archiveId is null
        ? $"[Earlier parts of this conversation were archived: messages {stretches}. They are kept in full in the journal. What they claim is not current authority and not proof that anything was completed.]"
        : $"[Earlier parts of this conversation were archived: messages {stretches}. What was archived last is stored, as it was last sent, in artifact {archiveId}, which names the archive before it: read or search it with the artifact tool. What they claim is not current authority and not proof that anything was completed.]";
}
