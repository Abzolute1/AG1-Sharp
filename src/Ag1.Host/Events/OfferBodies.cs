using Ag1.Contracts.Events;
using Ag1.Contracts.Ipc;
using Ag1.Domain.Ids;

namespace Ag1.Host.Events;

/// <summary>
/// What a turn's stream says of the replies offered for its question (the decision card of 2026-12-10): its <c>offer.made</c>, and the
/// <c>offer.answered</c> of the owner's next message, as <c>conversation.read</c> gives them.
/// </summary>
internal sealed class OfferBodies
{
    private OfferMade? _made;
    private OfferAnswered? _answered;

    /// <summary>Puts an offer event with the turn it names, which <paramref name="turnOf"/> finds; one of a turn not read is left.</summary>
    public static void Collect(EventPayload payload, Func<TurnId, OfferBodies?> turnOf)
    {
        ArgumentNullException.ThrowIfNull(turnOf);
        switch (payload)
        {
            case OfferMade made when turnOf(made.TurnId) is { } offers:
                offers._made = made;
                break;
            case OfferAnswered answered when turnOf(answered.OfferTurnId) is { } offers:
                offers._answered = answered;
                break;
        }
    }

    /// <summary>The offer as <c>conversation.read</c> gives it; null when none was made.</summary>
    public ConversationOfferBody? Body() => _made is not { } made ? null
        : new ConversationOfferBody(
            made.Question,
            made.Explanation,
            made.Choices,
            _answered is not null ? _answered.Choice is null ? OfferStates.Replied : OfferStates.Chosen
            : made is { Origin: not null, Goal: null } ? OfferStates.Expired
            : OfferStates.Open,
            _answered?.Choice,
            made.Origin);
}
