using Ag1.Contracts.Events;
using Ag1.Domain.Ids;
using Ag1.Domain.Primitives;

namespace Ag1.Journal.Rows;

/// <summary>The <c>turns</c> projection (journal schema 3): one turn of a session and where its current request stands.</summary>
/// <param name="TurnId">The turn.</param>
/// <param name="SessionId">The session it belongs to.</param>
/// <param name="State">Open or ended.</param>
/// <param name="Outcome">How it ended; null while it is open.</param>
/// <param name="Requests">How many model requests have been answered.</param>
/// <param name="PendingRequest">The number of the request that was compiled and is not answered yet.</param>
/// <param name="PendingDigest">The digest of that request.</param>
/// <param name="PendingSent">Whether that request has been recorded as leaving for the model.</param>
/// <param name="StartedSeq">The sequence number of <c>turn.started</c>.</param>
/// <param name="EndedSeq">The sequence number of <c>turn.ended</c>.</param>
public sealed record TurnRow(
    TurnId TurnId,
    SessionId SessionId,
    TurnState State,
    TurnOutcome? Outcome,
    int Requests,
    int? PendingRequest,
    Sha256Digest? PendingDigest,
    bool PendingSent,
    Seq StartedSeq,
    Seq? EndedSeq);
