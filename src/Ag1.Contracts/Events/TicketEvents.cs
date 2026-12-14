using Ag1.Domain.Ids;
using Ag1.Domain.Primitives;
using Ag1.Domain.StateMachines;

namespace Ag1.Contracts.Events;

/// <summary><c>ticket.issued</c>: an authorised operation may start once, before the ticket expires.</summary>
public sealed record TicketIssued(
    TicketId TicketId,
    OperationId OperationId,
    Sha256Digest ActionDigest,
    DateTimeOffset ExpiresUtc) : EventPayload;

/// <summary>
/// <c>ticket.consumed</c>: the ticket is used, once, in the same batch as the <c>op.started</c> it permits.
/// </summary>
public sealed record TicketConsumed(TicketId TicketId, OperationId OperationId, Sha256Digest ActionDigest) : EventPayload;

/// <summary><c>ticket.voided</c>.</summary>
public sealed record TicketVoided(TicketId TicketId, VoidReason Reason) : EventPayload;
