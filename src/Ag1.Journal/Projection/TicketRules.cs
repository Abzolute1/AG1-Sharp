using Ag1.Contracts.Events;
using Ag1.Domain.Errors;
using Ag1.Domain.Ids;
using Ag1.Domain.StateMachines;
using Ag1.Journal.Rows;
using Ag1.Journal.Storage;

namespace Ag1.Journal.Projection;

/// <summary>
/// Projection rules for <c>ticket.*</c> events (design spec §7.3.4). This is the second-stage authority check:
/// whatever an in-memory ticket object says, the journal re-checks epoch, expiry, action and prior use at the
/// moment the consumption is appended (AC-1.26).
/// </summary>
internal static class TicketRules
{
    public static void Issue(TicketIssued issued, SessionRow session, in EventContext context, JournalTables tables)
    {
        OperationRow operation = OperationRules.Load(issued.OperationId, session, tables);
        if (operation.State != OperationState.Authorized)
        {
            throw Reject.Precondition($"A ticket can be issued only for an authorised operation; {operation.OperationId} is {operation.State}.");
        }

        if (tables.Tickets.Find(issued.TicketId) is not null)
        {
            throw Reject.AlreadyExists($"Ticket {issued.TicketId}");
        }

        if (tables.Tickets.HasLiveTicket(operation.OperationId))
        {
            throw Reject.Precondition($"Operation {operation.OperationId} already has an unused ticket.");
        }

        if (issued.ActionDigest != operation.ActionDigest)
        {
            throw Reject.Authority(ErrorCodes.TicketDigestMismatch, "The ticket is for a different action than its operation.");
        }

        if (issued.ExpiresUtc <= context.OccurredUtc)
        {
            throw Reject.InvalidPayload("A ticket must expire after it is issued.");
        }

        tables.Tickets.Insert(new TicketRow(
            issued.TicketId,
            operation.OperationId,
            context.Epoch,
            issued.ActionDigest,
            context.OccurredUtc,
            issued.ExpiresUtc,
            ConsumedSeq: null,
            VoidedSeq: null));
    }

    public static void Consume(TicketConsumed consumed, SessionRow session, in EventContext context, JournalTables tables)
    {
        TicketRow ticket = Load(consumed.TicketId, session, tables, out OperationRow operation);
        if (ticket.Epoch != context.Epoch)
        {
            throw Reject.Authority(ErrorCodes.TicketFenced, $"Ticket {ticket.TicketId} belongs to writer epoch {ticket.Epoch}.");
        }

        RequireUnused(ticket);
        if (context.OccurredUtc >= ticket.ExpiresUtc)
        {
            throw Reject.Authority(ErrorCodes.TicketExpired, $"Ticket {ticket.TicketId} has expired.");
        }

        if (consumed.OperationId != ticket.OperationId)
        {
            throw Reject.Precondition($"Ticket {ticket.TicketId} belongs to another operation.");
        }

        if (consumed.ActionDigest != ticket.ActionDigest || ticket.ActionDigest != operation.ActionDigest)
        {
            throw Reject.Authority(ErrorCodes.TicketDigestMismatch, $"Ticket {ticket.TicketId} is for a different action.");
        }

        if (!tables.Tickets.TryConsume(ticket.TicketId, context.Epoch, context.Seq))
        {
            throw Reject.Authority(ErrorCodes.TicketAlreadyConsumed, $"Ticket {ticket.TicketId} could not be consumed.");
        }

        if (!context.Replaying)
        {
            context.Batch.TicketConsumed(ticket.TicketId, ticket.OperationId);
        }
    }

    public static void Void(TicketVoided voided, SessionRow session, in EventContext context, JournalTables tables)
    {
        TicketRow ticket = Load(voided.TicketId, session, tables, out _);
        RequireUnused(ticket);
        if (!tables.Tickets.TryVoid(ticket.TicketId, context.Seq))
        {
            throw Reject.Authority(ErrorCodes.TicketVoided, $"Ticket {ticket.TicketId} could not be voided.");
        }
    }

    private static TicketRow Load(TicketId id, SessionRow session, JournalTables tables, out OperationRow operation)
    {
        TicketRow ticket = tables.Tickets.Find(id) ?? throw Reject.NotFound($"Ticket {id}");
        operation = OperationRules.Load(ticket.OperationId, session, tables);
        return ticket;
    }

    private static void RequireUnused(TicketRow ticket)
    {
        if (ticket.ConsumedSeq is not null)
        {
            throw Reject.Authority(ErrorCodes.TicketAlreadyConsumed, $"Ticket {ticket.TicketId} has already been used.");
        }

        if (ticket.VoidedSeq is not null)
        {
            throw Reject.Authority(ErrorCodes.TicketVoided, $"Ticket {ticket.TicketId} has been voided.");
        }
    }
}
