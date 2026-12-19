using Ag1.Contracts.Model;

namespace Ag1.Kernel.Context.Compiler;

/// <summary>
/// What each recorded tail of a projection costs on its wire (audit 2026-12-02, V8). On the Anthropic wire a tail is written as what
/// changed since the tail before it in the same user turn, and any user message, a marker among them, starts a turn afresh; so what a
/// tail costs depends on what the projection shows before it, and is settled by walking the projection as the wire writes it.
/// </summary>
internal static class TailCosts
{
    /// <summary>
    /// Sets the cost of every projected tail of <paramref name="slots"/>, with <paramref name="markers"/> standing where they stand. Returns
    /// the units the wire writes for the live state after them (<see cref="CompileOptions.Live"/>), by the same rule; null without one.
    /// </summary>
    public static int? Settle(Slot[] slots, IReadOnlyList<Marker> markers, CompileOptions options)
    {
        if (!options.Wire.SendsRecordedTails)
        {
            return null;
        }

        if (!Array.Exists(slots, static slot => slot.Item is TailItem))
        {
            // No state is available to diff against, so the live state is always sent whole.
            return options.Live?.Tail.Text.Length;
        }

        // A wire may write a tail whole again once the last whole one stands far back (TailText.InPlace): the distance is counted here as
        // the wire counts it, over what the projection shows, so that both choose alike.
        // A wire that keeps every state in place writes a state after the one before it across user messages and markers too (TailText.InPlace).
        int? wholeAfter = options.Wire.WholeTailAfter;
        bool turnScoped = !options.Wire.WritesChangedLines;
        long sinceWhole = 0;
        int marker = 0;
        TailItem? previous = null;
        foreach (Slot slot in slots)
        {
            for (; marker < markers.Count && markers[marker].Index <= slot.Index; marker++)
            {
                previous = turnScoped ? null : previous;
                sinceWhole += markers[marker].Form.Message is { } form ? TailText.SentUnits(form) : 0;
            }

            switch (slot.Message)
            {
                case UserMessage user:
                    previous = turnScoped ? null : previous;
                    sinceWhole += TailText.SentUnits(user);
                    break;
                case TailMessage tail when slot.Item is TailItem item:
                    bool whole = previous is null || sinceWhole > wholeAfter;
                    slot.Tokens = options.Wire.Tokens(item, tail, whole ? null : previous, options.Budget);
                    sinceWhole = (whole ? 0 : sinceWhole) + (whole ? tail.Text.Length : item.UnitsAfter(previous!, options.Wire.WritesChangedLines));
                    previous = item;
                    break;
                case { } message:
                    sinceWhole += TailText.SentUnits(message);
                    break;
                default:
                    break;
            }
        }

        if (options.Live is not { } live)
        {
            return null;
        }

        // The live state comes last, after any marker that stands after the last message: written after the last state shown, or whole.
        for (; marker < markers.Count; marker++)
        {
            sinceWhole += markers[marker].Form.Message is { } form ? TailText.SentUnits(form) : 0;
        }

        return previous is null || sinceWhole > wholeAfter
            ? live.Tail.Text.Length
            : TailText.Lines(live.Tail.Text, previous.Message.Text).Length;
    }
}
