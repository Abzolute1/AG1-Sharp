using System.Text.Json;
using Ag1.Contracts.Events;
using Ag1.Contracts.Model;

namespace Ag1.Kernel.Context.Compiler;

/// <summary>
/// The end of a compile: the markers worded for the projection the ladder left, the rebase they make where they change, the reasoning
/// that is void, the tails' costs as the wire writes them, and the projection with what it reports of itself (design spec §7.12.7).
/// </summary>
internal static class PassResult
{
    /// <summary>The tool whose reads of stubbed results are counted (seam for pass 2B).</summary>
    private const string ArtifactTool = "artifact";

    public static CompileResult Of(ReductionPass pass, CompileOptions options, int leasedTokens)
    {
        Slot[] slots = pass.Slots;
        IReadOnlyList<Marker> initial = pass.Book.Initial;
        IReadOnlyList<Marker> markers = pass.Book.Final();
        foreach (Marker marker in initial.Where(marker => !markers.Contains(marker)).Concat(markers.Where(marker => !initial.Contains(marker))))
        {
            pass.NoteMarkerChange(marker.Index);
        }

        pass.DropReasoningAfterChanges();
        pass.SettleTails(markers);

        var projection = new List<ModelMessage>(slots.Length + markers.Count + 1);
        var positions = new List<long>(slots.Length + markers.Count + 1);
        int next = 0;

        // The skills that left with archived or summarised messages stand right after the last marker that names what left (skills of 2026-12-10).
        (UserMessage? pins, int pinTokens) = SkillPins.Reattached(slots, options);
        int pinAfter = pins is null ? -1 : markers.ToList().FindLastIndex(static marker => marker.Kind is MarkerKind.Custody or MarkerKind.Summary);
        foreach (Slot slot in slots)
        {
            // Where they stand before the same message, the summary comes first, then the custody marker, then a catalog marker.
            for (; next < markers.Count && markers[next].Index == slot.Index; next++)
            {
                projection.Add(markers[next].Form.Message!);
                positions.Add(markers[next].BeforeSeq);
                if (next == pinAfter)
                {
                    projection.Add(pins!);
                    positions.Add(markers[next].BeforeSeq);
                }
            }

            if (slot.Message is { } message)
            {
                projection.Add(message);
                positions.Add(slot.Item.Seq);
            }
        }

        int markerTokens = markers.Sum(pass.Book.Cost) + (pinAfter >= 0 ? pinTokens : 0);
        (int firstChanged, _) = pass.FirstChanges;
        bool rebase = firstChanged < int.MaxValue;
        int unchanged = SentBefore(slots, initial, rebase ? firstChanged : Math.Min(options.Admitted, slots.Length), options.Admitted);
        int after = pass.Messages + markerTokens;
        long correction = pass.Correction;

        // F with the live state as the wire writes it after this projection, where it is written as what changed (CompileOptions.Live).
        // Over the target by what it measures: not the states kept in place, nor the live state's saving (CompileOptions.StatesOffTarget).
        (int fixedTokens, long offTarget) = (pass.Fixed, pass.OffTarget);
        var totals = new ProjectionTotals(slots, options, firstChanged);
        var stats = new CompileStats(
            pass.Before,
            after,
            options.Budget.Target,
            options.Budget.LowWater,
            fixedTokens,
            totals.Protected,
            leasedTokens,
            totals.Resident,
            (int)Math.Max(0, fixedTokens + after + correction - offTarget - options.Budget.Target),
            unchanged,
            rebase,
            rebase ? unchanged : -1,
            totals.ReducedTo,
            totals.AtRung)
        {
            ProtectedTokens = totals.ProtectedTokens,
            Correction = correction,
            OutsideView = totals.OutsideView,
            FetchedBack = FetchedBack(slots),
            ResultTokens = totals.Results,
            CacheLostTokens = totals.Lost,
            Retrievable = totals.Retrievable,
            LiveUnits = pass.LiveUnits,
            OffTarget = offTarget,
        };

        // One ledger entry for each message that moved, with the rung it ended at, in the order they first moved.
        return new CompileResult(projection, [.. pass.Changed.Select(static slot => new LedgerEntry(slot.Item.Seq, slot.Rung))], markers, stats) { Positions = positions, SkillsKept = pinAfter >= 0 ? pins : null };
    }

    /// <summary>How many messages of the projection an earlier request sent stood before the slot at <paramref name="index"/>.</summary>
    private static int SentBefore(Slot[] slots, IReadOnlyList<Marker> initial, int index, int admitted)
    {
        int end = Math.Min(index, Math.Min(admitted, slots.Length));
        int sent = 0;
        for (int at = 0; at < end; at++)
        {
            sent += slots[at].InitiallyProjected ? 1 : 0;
        }

        return sent + initial.Count(marker => marker.Index < index && marker.Index < admitted);
    }

    /// <summary>
    /// How many <c>artifact</c> reads since the last prompt asked for the artifact of a result this projection shows as a stub or less (context
    /// pass 2B): content the model wanted back. A result shaped when it arrived is left out while it stands so: reading parts of it is how it
    /// is meant to be used, not a sign that the view is too lean.
    /// </summary>
    private static int FetchedBack(Slot[] slots)
    {
        HashSet<string>? stubbed = null;
        int fetched = 0;
        for (int index = Math.Max(0, Array.FindLastIndex(slots, static slot => slot.Item is UserItem { IsUpdate: false })); index < slots.Length; index++)
        {
            if (slots[index].Item is not AssistantItem answer)
            {
                continue;
            }

            foreach (AssistantBlock block in answer.Message.Blocks)
            {
                // A read of what the view shows in part, or a search across the store, which is the model looking for what it no longer sees.
                if (block is not ToolCallBlock { Name: ArtifactTool } call)
                {
                    continue;
                }

                stubbed ??= new HashSet<string>(
                    slots.Where(static slot => slot is { IsStub: true } && !(slot.Rung == Rung.ResultStub && ((ResultItem)slot.Item).Shaped))
                        .Select(static slot => ((ResultItem)slot.Item).Stored!.ArtifactId),
                    StringComparer.Ordinal);
                if (stubbed.Count == 0)
                {
                    return 0;
                }

                var (op, id) = Asked(call.ArgumentsText);
                fetched += (op switch
                {
                    "read" => id is not null && stubbed.Contains(id),
                    "search" => id is null || stubbed.Contains(id),
                    _ => false,
                }) ? 1 : 0;
            }
        }

        return fetched;
    }

    /// <summary>The artifact a call's arguments read, when they are <c>{"op":"read","id":...}</c>; null otherwise.</summary>
    private static (string? Op, string? Id) Asked(string arguments)
    {
        try
        {
            using JsonDocument parsed = JsonDocument.Parse(arguments);
            if (parsed.RootElement is not { ValueKind: JsonValueKind.Object } root || !root.TryGetProperty("op", out JsonElement op) || op.ValueKind != JsonValueKind.String)
            {
                return (null, null);
            }

            return (op.GetString(), root.TryGetProperty("id", out JsonElement id) && id.ValueKind == JsonValueKind.String ? id.GetString() : null);
        }
        catch (JsonException)
        {
            return (null, null);
        }
    }
}
