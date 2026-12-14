using Ag1.Contracts.Events;

namespace Ag1.Kernel.Sessions;

/// <summary>
/// The session's offer that waits for the owner (the decision card of 2026-12-10): the latest <c>offer.made</c> no <c>offer.answered</c>
/// has followed. The next turn the owner starts answers it, by a reply pressed or by words of their own.
/// </summary>
public sealed class OfferRecord
{
    /// <summary>The offer that waits; null when none does.</summary>
    public OfferMade? Open { get; private set; }

    /// <summary>Applies one event of the session's stream; only the two offer events change it.</summary>
    public void Apply(EventPayload payload)
    {
        switch (payload)
        {
            case OfferMade made:
                Open = made;
                break;
            case OfferAnswered answered when Open is { } open && open.TurnId == answered.OfferTurnId:
                Open = null;
                break;
        }
    }

    /// <summary>
    /// What the owner's message <paramref name="prompt"/>, starting turn <paramref name="turn"/>, does to the open offer: answers it as a
    /// pressed reply when <paramref name="pick"/> names the open offer and one of its replies and the message is that reply's text exactly,
    /// else as a reply of the owner's own. Null when no offer waits.
    /// </summary>
    /// <remarks>An offer the harness made (2026-12-11) is answered by the reply the pick names whatever the prompt, since the harness acts on it.</remarks>
    public OfferAnswered? AnswerOf(Domain.Ids.TurnId turn, string prompt, OfferPick? pick) =>
        Open is not { } open ? null
        : pick is { } chosen && chosen.TurnId == open.TurnId && chosen.Choice >= 0 && chosen.Choice < open.Choices.Count
            && (open.Origin is not null || string.Equals(open.Choices[chosen.Choice], prompt, StringComparison.Ordinal))
            ? new OfferAnswered(open.TurnId, turn, chosen.Choice)
            : new OfferAnswered(open.TurnId, turn);

    /// <summary>
    /// The events the start of turn <paramref name="turn"/> adds for the offer that waits: its answer by the owner's message, or none when no
    /// offer waits or the harness started the turn itself (<paramref name="harnessStarted"/>), which answers nothing.
    /// </summary>
    public EventPayload[] Answers(Domain.Ids.TurnId turn, string prompt, OfferPick? pick, bool harnessStarted) =>
        !harnessStarted && AnswerOf(turn, prompt, pick) is { } answered ? [answered] : [];
}
