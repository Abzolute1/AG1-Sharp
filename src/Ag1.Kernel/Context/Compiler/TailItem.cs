using Ag1.Contracts.Model;

namespace Ag1.Kernel.Context.Compiler;

/// <summary>
/// The harness's state as a request showed it, recorded before the answer the model wrote after it (audit 2026-12-02, V1). It is the
/// request's tail, the very bytes that were stored as its part, so that every later request shows the answer after exactly what the
/// model saw. It is never reduced on its own: it leaves the projection only with its answer.
/// </summary>
/// <param name="Seq">The message's position in the conversation.</param>
/// <param name="Message">The tail as it was sent.</param>
internal sealed record TailItem(long Seq, TailMessage Message) : BranchItem(Seq)
{
    private (long Seq, bool Lines, int Units)? _after;

    /// <inheritdoc />
    public override ModelMessage Written => Message;

    /// <summary>
    /// The UTF-16 units a wire writes for this state when <paramref name="previous"/> is the state before it in the same user turn (V8):
    /// the sections that changed, or the whole text (<see cref="TailText.Of"/>, the Anthropic wire); with <paramref name="lines"/>, a changed
    /// section as its lines added and gone when shorter (<see cref="TailText.Lines"/>, a wire that keeps every state in place). Worked out
    /// once for a predecessor and kept: it is a function of the two.
    /// </summary>
    public int UnitsAfter(TailItem previous, bool lines = false)
    {
        if (_after is not { } known || known.Seq != previous.Seq || known.Lines != lines)
        {
            string text = lines ? TailText.Lines(Message.Text, previous.Message.Text) : TailText.Of(Message.Text, previous.Message.Text);
            known = (previous.Seq, lines, text.Length);
            _after = known;
        }

        return known.Units;
    }

    /// <inheritdoc />
    public bool Equals(TailItem? other) => other is not null && Seq == other.Seq && Equals(Message, other.Message);

    /// <inheritdoc />
    public override int GetHashCode() => HashCode.Combine(Seq, Message);
}
