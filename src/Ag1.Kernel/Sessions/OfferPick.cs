using Ag1.Domain.Ids;

namespace Ag1.Kernel.Sessions;

/// <summary>
/// The reply of an offer the owner pressed, as their window said it (the decision card of 2026-12-10): the offer's turn and the reply's
/// index. It only decides how the journal records the message; the message the model is given is the same either way.
/// </summary>
/// <param name="TurnId">The turn whose offer it is.</param>
/// <param name="Choice">The index of the reply, from 0.</param>
public sealed record OfferPick(TurnId TurnId, int Choice);
