using System.Runtime.InteropServices;
using Ag1.Contracts.Events;
using Ag1.Domain.Errors;
using Ag1.Domain.Ids;
using Ag1.Domain.Primitives;
using Ag1.Domain.StateMachines;
using Ag1.Journal.Rows;
using Ag1.Journal.Storage;

namespace Ag1.Journal.Projection;

/// <summary>Projection rules for <c>op.*</c> events (design spec §7.3.4).</summary>
internal static class OperationRules
{
    private const int MaxTokenLength = 64;
    private const int MaxReasonLength = 128;

    /// <summary>Loads an operation and proves it belongs to the session whose stream the event is on.</summary>
    public static OperationRow Load(OperationId id, SessionRow session, JournalTables tables)
    {
        OperationRow operation = tables.Operations.Find(id) ?? throw Reject.NotFound($"Operation {id}");
        return operation.SessionId == session.SessionId
            ? operation
            : throw Reject.Precondition($"Operation {id} belongs to another session.");
    }

    public static ApplyOutcome Propose(OpProposed proposed, SessionRow session, in EventContext context, JournalTables tables)
    {
        if (!IsToken(proposed.Kind))
        {
            throw Reject.InvalidPayload("An operation kind is a short lowercase token.");
        }

        if (tables.Operations.FindByIdempotencyKey(proposed.IdempotencyKey) is { } existing)
        {
            return existing.ActionDigest == proposed.ActionDigest
                ? ApplyOutcome.Replay(existing.ProposedSeq)
                : throw new JournalException(ErrorCodes.IdempotencyMismatch, "The idempotency key was already used for a different action.");
        }

        SessionRules.RequireActive(session, "An operation cannot be proposed:");
        if (tables.Operations.Find(proposed.OperationId) is not null)
        {
            throw Reject.AlreadyExists($"Operation {proposed.OperationId}");
        }

        tables.Operations.Insert(new OperationRow(
            proposed.OperationId,
            session.SessionId,
            proposed.Kind,
            proposed.IdempotencyKey,
            OperationState.Proposed,
            EffectCertainty.None,
            proposed.ActionDigest,
            ResultDigest: null,
            context.Epoch,
            EpochStarted: null,
            context.Seq,
            context.Seq));
        GoalRules.OnProposed(proposed, session, tables);
        return ApplyOutcome.Applied;
    }

    public static void Authorize(OpAuthorized authorized, SessionRow session, in EventContext context, JournalTables tables)
    {
        OperationRow operation = Load(authorized.OperationId, session, tables);
        if (authorized.Basis == AuthorizationBasis.Policy)
        {
            if (authorized.ApprovalId is not null || operation.State != OperationState.Proposed)
            {
                throw Illegal(operation, "authorisation by policy requires a proposed operation and no approval");
            }
        }
        else
        {
            RequireApprovalConsumed(authorized, operation, context, tables);
        }

        Move(operation, OperationTrigger.Authorize, context, tables);
    }

    public static void Start(OpStarted started, SessionRow session, in EventContext context, JournalTables tables)
    {
        OperationRow operation = Load(started.OperationId, session, tables);
        if ((started.TargetBefore is null) != (started.TargetIntended is null))
        {
            throw Reject.InvalidPayload("The before and intended target digests are recorded together or not at all.");
        }

        if (operation.State != OperationState.Authorized)
        {
            throw Illegal(operation, "only an authorised operation can start");
        }

        bool ticketConsumed = context.Replaying
            ? tables.Tickets.Find(started.TicketId) is { ConsumedSeq: not null } ticket && ticket.OperationId == operation.OperationId
            : context.Batch.TryDischargeTicket(started.TicketId, operation.OperationId);
        if (!ticketConsumed)
        {
            throw Reject.Precondition("op.started requires ticket.consumed for one of its tickets earlier in the same batch.");
        }

        tables.Operations.Update(operation with
        {
            State = OperationState.Started,
            Effect = EffectCertainty.Unknown,
            EpochStarted = context.Epoch,
            LastSeq = context.Seq,
        });
    }

    /// <summary>Applies <c>op.succeeded</c> or <c>op.failed</c>. Settling again with the same digest is a repeat.</summary>
    public static ApplyOutcome Settle(SettleRequest settle, SessionRow session, in EventContext context, JournalTables tables)
    {
        OperationRow operation = Load(settle.OperationId, session, tables);
        OperationState settled = settle.Trigger == OperationTrigger.Succeed ? OperationState.Succeeded : OperationState.Failed;
        if (operation.State == settled)
        {
            return operation.ResultDigest == settle.ResultDigest
                ? ApplyOutcome.Replay(operation.LastSeq)
                : throw new JournalException(ErrorCodes.ResultMismatch, $"Operation {settle.OperationId} was already settled with a different result.");
        }

        if (!Enum.IsDefined(settle.Effect) || (settle.Trigger == OperationTrigger.Succeed && settle.Effect == EffectCertainty.Unknown))
        {
            throw Reject.InvalidPayload("A successful operation reports its effect as None or Committed.");
        }

        OperationState next = Reject.Require(OperationMachine.Next(operation.State, settle.Trigger), $"operation {operation.State} + {settle.Trigger}");
        OperationRow updated = operation with { State = next, Effect = settle.Effect, ResultDigest = settle.ResultDigest, LastSeq = context.Seq };
        tables.Operations.Update(updated);
        JobRules.Settled(updated, context, tables);
        context.Batch.OperationSettled(operation.OperationId);
        if (next == OperationState.Succeeded && operation.Kind is "write" or "edit")
        {
            // The repetition guard's records of a target are cleared only in the batch of a successful mutation (schema 6, D7).
            context.Batch.MutationSucceeded();
        }

        return ApplyOutcome.Applied;
    }

    public static ApplyOutcome Fail(OpFailed failed, SessionRow session, in EventContext context, JournalTables tables)
    {
        if (!ErrorCode.IsWellFormed(failed.ErrorCode))
        {
            throw Reject.InvalidPayload("A failed operation carries an error code of the form AG1-<AREA>-<nnn>.");
        }

        return Settle(new SettleRequest(failed.OperationId, OperationTrigger.Fail, failed.ResultDigest, failed.Effect), session, context, tables);
    }

    public static void Cancel(OpCancelled cancelled, SessionRow session, in EventContext context, JournalTables tables)
    {
        OperationRow operation = Load(cancelled.OperationId, session, tables);
        bool effectAllowed = operation.State == OperationState.Started
            ? cancelled.Effect is EffectCertainty.None or EffectCertainty.Unknown
            : cancelled.Effect == EffectCertainty.None;
        if (!effectAllowed)
        {
            throw Reject.InvalidPayload("A cancelled operation has effect None, or Unknown if it had started.");
        }

        Move(operation with { Effect = cancelled.Effect }, OperationTrigger.Cancel, context, tables);
    }

    public static void Interrupt(OpInterrupted interrupted, SessionRow session, in EventContext context, JournalTables tables)
    {
        if (interrupted.Effect != EffectCertainty.Unknown)
        {
            throw Reject.InvalidPayload("An interrupted operation has an unknown effect.");
        }

        Move(Load(interrupted.OperationId, session, tables), OperationTrigger.Interrupt, context, tables);
    }

    /// <summary>Records evidence about an unknown effect. Allowed once; the operation's state never changes.</summary>
    public static void ResolveEffect(OpEffectResolved resolved, SessionRow session, in EventContext context, JournalTables tables)
    {
        OperationRow operation = Load(resolved.OperationId, session, tables);
        bool resolvable = operation.State is OperationState.Interrupted or OperationState.Cancelled
            && operation.Effect == EffectCertainty.Unknown;
        if (!resolvable)
        {
            throw Reject.Precondition($"The effect of operation {operation.OperationId} ({operation.State}, {operation.Effect}) cannot be resolved.");
        }

        if (resolved.Effect is not (EffectCertainty.None or EffectCertainty.Committed))
        {
            throw Reject.InvalidPayload("An effect resolves to None or Committed.");
        }

        OperationRow updated = operation with { Effect = resolved.Effect, LastSeq = context.Seq };
        tables.Operations.Update(updated);
        JobRules.Settled(updated, context, tables);
    }

    public static void Deny(OpDenied denied, SessionRow session, in EventContext context, JournalTables tables)
    {
        if (!IsReason(denied.Reason))
        {
            throw Reject.InvalidPayload("A denial reason is a code of 1 to 128 printable ASCII characters.");
        }

        Move(Load(denied.OperationId, session, tables), OperationTrigger.Deny, context, tables);
    }

    /// <summary>Applies a trigger that has no rule of its own beyond the state machine.</summary>
    public static void Move(OperationId id, OperationTrigger trigger, SessionRow session, in EventContext context, JournalTables tables) =>
        Move(Load(id, session, tables), trigger, context, tables);

    private static void Move(OperationRow operation, OperationTrigger trigger, in EventContext context, JournalTables tables)
    {
        OperationState next = Reject.Require(OperationMachine.Next(operation.State, trigger), $"operation {operation.State} + {trigger}");
        OperationRow updated = operation with { State = next, LastSeq = context.Seq };
        tables.Operations.Update(updated);
        JobRules.Settled(updated, context, tables);
    }

    private static void RequireApprovalConsumed(OpAuthorized authorized, OperationRow operation, in EventContext context, JournalTables tables)
    {
        if (authorized.ApprovalId is not { } approvalId || operation.State != OperationState.AwaitingApproval)
        {
            throw Illegal(operation, "authorisation by approval requires an operation awaiting approval and names the approval");
        }

        bool consumed = context.Replaying
            ? tables.Approvals.Find(approvalId) is { State: ApprovalState.Consumed } approval && approval.OperationId == operation.OperationId
            : context.Batch.TryDischargeApproval(approvalId, operation.OperationId);
        if (!consumed)
        {
            throw Reject.Precondition("op.authorized by approval requires approval.consumed for that approval earlier in the same batch.");
        }
    }

    private static JournalException Illegal(OperationRow operation, string why) =>
        new(ErrorCodes.IllegalTransition, $"Illegal transition for operation {operation.OperationId} in state {operation.State}: {why}.");

    private static bool IsToken(string text)
    {
        if (text.Length is 0 or > MaxTokenLength || text[0] is < 'a' or > 'z')
        {
            return false;
        }

        foreach (char c in text)
        {
            if (c is not ((>= 'a' and <= 'z') or (>= '0' and <= '9') or '.' or '_' or '-' or ':'))
            {
                return false;
            }
        }

        return true;
    }

    private static bool IsReason(string text)
    {
        if (text.Length is 0 or > MaxReasonLength)
        {
            return false;
        }

        foreach (char c in text)
        {
            if (c is < ' ' or > '~')
            {
                return false;
            }
        }

        return true;
    }

    /// <summary>The common part of <c>op.succeeded</c> and <c>op.failed</c>.</summary>
    [StructLayout(LayoutKind.Auto)]
    internal readonly record struct SettleRequest(
        OperationId OperationId,
        OperationTrigger Trigger,
        Sha256Digest ResultDigest,
        EffectCertainty Effect);
}
