using Ag1.Contracts.Events;
using Ag1.Domain.Ids;
using Ag1.Journal.Rows;
using Ag1.Journal.Storage;

namespace Ag1.Journal.Projection;

/// <summary>
/// The projection rules of the decision card (2026-12-10): <c>offer.made</c> names an open turn of its session and is well formed, and
/// <c>offer.answered</c> names a turn of its session for the offer and the open turn it starts. Neither changes a table; the session's
/// stream is what the Host and the Kernel read them from.
/// </summary>
internal static class OfferRules
{
    public static void Made(OfferMade made, SessionRow session, JournalTables tables)
    {
        if (OfferLimits.Problem(made) is { } problem)
        {
            throw Reject.InvalidPayload($"An offer is malformed: {problem}.");
        }

        if (Turn(made.TurnId, session, tables).State != TurnState.Open)
        {
            throw Reject.Precondition($"Turn {made.TurnId} has ended; an offer is made before its turn ends.");
        }
    }

    public static void Answered(OfferAnswered answered, SessionRow session, JournalTables tables)
    {
        if (answered.Choice is < 0 or >= OfferLimits.MaxChoices)
        {
            throw Reject.InvalidPayload($"A chosen reply is 0 to {OfferLimits.MaxChoices - 1}.");
        }

        _ = Turn(answered.OfferTurnId, session, tables);
        if (Turn(answered.TurnId, session, tables).State != TurnState.Open)
        {
            throw Reject.Precondition($"Turn {answered.TurnId} has ended; an offer is answered as the turn of the answer starts.");
        }
    }

    private static TurnRow Turn(TurnId id, SessionRow session, JournalTables tables)
    {
        TurnRow turn = tables.Turns.Find(id) ?? throw Reject.NotFound($"Turn {id}");
        return turn.SessionId == session.SessionId ? turn : throw Reject.Precondition($"Turn {id} belongs to another session.");
    }
}
