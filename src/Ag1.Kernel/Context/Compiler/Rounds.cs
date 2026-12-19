using Ag1.Contracts.Events;
using Ag1.Contracts.Model;

namespace Ag1.Kernel.Context.Compiler;

/// <summary>
/// The tool rounds of a compile as R5 sees them (design spec §7.12.3; audit 2026-12-02, X5, V16): where a round begins, which one ends
/// right before another, whether one may be pruned, and what pruning it saves.
/// </summary>
internal sealed class Rounds(Slot[] slots, CompileOptions options)
{
    private readonly Slot[] _slots = slots;
    private readonly CompileOptions _options = options;

    /// <summary>Where the round of <paramref name="answer"/> begins: at the tail it was written after, when there is one.</summary>
    public int Start(Slot answer) => answer.Index > 0 && _slots[answer.Index - 1].Item is TailItem ? answer.Index - 1 : answer.Index;

    /// <summary>The prunable answer whose round ends right before <paramref name="start"/>; null when none does.</summary>
    public Slot? Before(int start)
    {
        int at = start - 1;
        while (at >= 0 && _slots[at].Item is ResultItem)
        {
            at--;
        }

        return at >= 0 && Prunable(_slots[at]) && _slots[at].Results.Max(static result => result.Index) + 1 == start ? _slots[at] : null;
    }

    /// <summary>Whether R5 may take the round of <paramref name="answer"/>: every result an evicted marker, nothing protected, nothing kept that must stay.</summary>
    public bool Prunable(Slot answer) =>
        answer is { Protected: false, Paired: true, Item: AssistantItem item, HasResults: true } && answer.Rung < Rung.RoundPruned
        && answer.Results.TrueForAll(static result => result is { Protected: false, Rung: Rung.MetadataEvicted })
        && !(_options.KeepsReasoning && KeepsTextWithoutReasoning(item));

    /// <summary>
    /// Last resort on a small local window. Even the handles of several parallel batches can
    /// overflow it. Archive an older complete batch only after every result in it has already
    /// become a handle. Keep the latest answer, owner messages, skills and leases in place.
    /// </summary>
    public void MakeRoomForLatest(ReductionPass pass)
    {
        int latest = Array.FindLastIndex(_slots, static slot => slot.Item is AssistantItem);
        int start = Array.FindLastIndex(_slots, static slot => slot.Item is UserItem { IsUpdate: false });
        // MarkerBook combines adjacent rounds in the same newest-first order as R5.
        for (int at = latest - 1; at > start && pass.Total > _options.ArrivalLine; at--)
        {
            Slot answer = _slots[at];
            if (answer is not { Paired: true, Pinned: false, Item: AssistantItem item, HasResults: true }
                || answer.Rung >= Rung.RoundPruned || answer.Index + answer.Results.Count >= latest
                || item.Message.Blocks.Count(static block => block is ToolCallBlock) != answer.Results.Count
                || (_options.KeepsReasoning && KeepsTextWithoutReasoning(item)))
            {
                continue;
            }

            long bytes = 0;
            int next = answer.Index + 1;
            foreach (Slot result in answer.Results)
            {
                if (result.Index != next || result is not { Rung: Rung.MetadataEvicted, Pinned: false, LeaseHeld: false, Item: ResultItem { Stored: { } stored, Leased: false } })
                {
                    break;
                }

                bytes += stored.Bytes;
                next++;
            }

            if (next == answer.Index + 1 + answer.Results.Count && Saving(answer) > pass.Book.StretchTokens(1, bytes))
            {
                (int first, int last) = pass.Remove([answer, .. answer.Results], Rung.RoundPruned);
                pass.Book.Pruned(first, last);
            }
        }
    }

    /// <summary>What pruning the round of <paramref name="answer"/> takes off the request: its results, its tail, and its answer but the text that stays.</summary>
    public int Saving(Slot answer)
    {
        int tail = answer.Index > 0 && _slots[answer.Index - 1] is { Item: TailItem } before ? before.Tokens : 0;
        int left = _options.Wire.Tokens(answer.Item, ContextCompiler.Projection(answer.Item, Rung.RoundPruned, _options).Message, null, _options.Budget);
        return answer.Results.Sum(static result => result.Tokens) + tail + answer.Tokens - left;
    }

    /// <summary>Whether pruning the answer's round would leave its text in view without the reasoning it was written with.</summary>
    private static bool KeepsTextWithoutReasoning(AssistantItem answer) =>
        answer.Message.Blocks.Any(static block => block is ThinkingBlock) && answer.Message.Blocks.Any(static block => block is TextBlock { Text.Length: > 0 });
}
