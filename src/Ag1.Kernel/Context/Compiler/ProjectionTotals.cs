using Ag1.Contracts.Events;

namespace Ag1.Kernel.Context.Compiler;

/// <summary>Accumulates the final projection counters in one scan without retaining groups of slots.</summary>
internal sealed class ProjectionTotals
{
    public ProjectionTotals(Slot[] slots, CompileOptions options, int firstChanged)
    {
        foreach (Slot slot in slots)
        {
            if (slot.Protected)
            {
                Protected++;
                ProtectedTokens += slot.Tokens;
            }

            if (slot.Changed)
            {
                ReducedTo[slot.Rung] = ReducedTo.GetValueOrDefault(slot.Rung) + 1;
            }

            if (slot.Rung > Rung.Verbatim)
            {
                AtRung[slot.Rung] = AtRung.GetValueOrDefault(slot.Rung) + 1;
                OutsideView += Math.Max(0, ContextCompiler.AsWritten(slot, options) - slot.Tokens);
                if (slot.Item is ResultItem { Stored: not null } or AssistantItem { Payloads.Count: > 0 })
                {
                    Retrievable++;
                }
            }

            Resident += slot.IsStub && slot.Rung < Rung.MetadataEvicted ? slot.Tokens : 0;
            Results += slot is { Item: ResultItem, Message: not null } ? slot.Tokens : 0;
            Lost += slot.Index >= firstChanged && slot.Index < options.Admitted ? slot.InitialTokens : 0;
        }
    }

    public Dictionary<Rung, int> ReducedTo { get; } = [];

    public Dictionary<Rung, int> AtRung { get; } = [];

    public int Protected { get; }

    public int ProtectedTokens { get; }

    public int Resident { get; }

    public int Retrievable { get; }

    public int Results { get; }

    public long Lost { get; }

    public long OutsideView { get; }
}
