using Ag1.Contracts.Events;
using Ag1.Domain.Errors;
using Ag1.Domain.Ids;
using Ag1.Domain.StateMachines;
using Ag1.Journal.Rows;
using Ag1.Journal.Storage;

namespace Ag1.Journal.Projection;

/// <summary>
/// Projection rules for <c>approval.*</c> events (design spec §7.3.4). Together they make an approval usable
/// for exactly one operation, once, before its expiry, in its own epoch, and only while the workspace and policy
/// are what they were when it was requested (SI-08).
/// </summary>
internal static class ApprovalRules
{
    public static void Request(ApprovalRequested requested, SessionRow session, in EventContext context, JournalTables tables)
    {
        OperationRow operation = OperationRules.Load(requested.OperationId, session, tables);
        if (operation.State != OperationState.AwaitingApproval)
        {
            throw Reject.Precondition($"An approval can be requested only for an operation awaiting approval; {operation.OperationId} is {operation.State}.");
        }

        if (tables.Approvals.Find(requested.ApprovalId) is not null)
        {
            throw Reject.AlreadyExists($"Approval {requested.ApprovalId}");
        }

        if (requested.ActionDigest != operation.ActionDigest)
        {
            throw Reject.Authority(ErrorCodes.ApprovalDigestMismatch, "The approval request is for a different action than its operation.");
        }

        RequireCurrent(requested.WorkspaceMutationSeq, requested.PolicyRevision == session.PolicyRevision, session);
        tables.Approvals.Insert(new ApprovalRow(
            requested.ApprovalId,
            operation.OperationId,
            ApprovalState.Requested,
            requested.ActionDigest,
            requested.WorkspaceMutationSeq,
            requested.PolicyRevision,
            context.OccurredUtc,
            context.OccurredUtc + ApprovalMachine.RequestTimeToLive,
            GrantedUtc: null,
            GrantExpiresUtc: null,
            context.Epoch,
            context.Seq));
    }

    public static void Grant(ApprovalGranted granted, SessionRow session, in EventContext context, JournalTables tables)
    {
        ApprovalRow approval = Load(granted.ApprovalId, session, tables);
        RequireEpoch(approval, context);
        ApprovalState next = Reject.Require(ApprovalMachine.Next(approval.State, ApprovalTrigger.Grant), $"approval {approval.State} + Grant");
        RequireCurrentPolicy(approval, context, tables);
        if (context.OccurredUtc >= approval.RequestExpiresUtc)
        {
            throw Reject.Authority(ErrorCodes.ApprovalExpired, $"Approval {approval.ApprovalId} was answered after its request expired.");
        }

        tables.Approvals.Update(approval with
        {
            State = next,
            GrantedUtc = context.OccurredUtc,
            GrantExpiresUtc = context.OccurredUtc + ApprovalMachine.GrantTimeToLive,
            LastSeq = context.Seq,
        });
    }

    public static void Consume(ApprovalConsumed consumed, SessionRow session, in EventContext context, JournalTables tables)
    {
        ApprovalRow approval = Load(consumed.ApprovalId, session, tables);
        RequireEpoch(approval, context);
        if (approval.State == ApprovalState.Consumed)
        {
            throw Reject.Authority(ErrorCodes.ApprovalAlreadyConsumed, $"Approval {approval.ApprovalId} has already been used.");
        }

        Reject.Require(ApprovalMachine.Next(approval.State, ApprovalTrigger.Consume), $"approval {approval.State} + Consume");
        if (approval.GrantExpiresUtc is not { } grantExpires || context.OccurredUtc >= grantExpires)
        {
            throw Reject.Authority(ErrorCodes.ApprovalExpired, $"The grant of approval {approval.ApprovalId} has expired.");
        }

        OperationRow operation = OperationRules.Load(OperationOf(approval), session, tables);
        if (consumed.OperationId != approval.OperationId)
        {
            throw Reject.Precondition($"Approval {approval.ApprovalId} belongs to another operation.");
        }

        if (consumed.ActionDigest != approval.ActionDigest || approval.ActionDigest != operation.ActionDigest)
        {
            throw Reject.Authority(ErrorCodes.ApprovalDigestMismatch, $"Approval {approval.ApprovalId} is for a different action.");
        }

        RequireCurrent(approval.WorkspaceMutationSeq, approval.PolicyRevision == session.PolicyRevision, session);
        RequireCurrentPolicy(approval, context, tables);
        if (!tables.Approvals.TryConsume(approval.ApprovalId, context.Epoch, context.Seq))
        {
            throw Reject.Authority(ErrorCodes.ApprovalAlreadyConsumed, $"Approval {approval.ApprovalId} could not be consumed.");
        }

        if (!context.Replaying)
        {
            context.Batch.ApprovalConsumed(approval.ApprovalId, operation.OperationId);
        }
    }

    /// <summary>Applies <c>approval.denied</c>, <c>approval.expired</c> or <c>approval.voided</c>.</summary>
    public static void End(ApprovalId id, ApprovalTrigger trigger, SessionRow session, in EventContext context, JournalTables tables)
    {
        ApprovalRow approval = Load(id, session, tables);
        ApprovalState next = Reject.Require(ApprovalMachine.Next(approval.State, trigger), $"approval {approval.State} + {trigger}");
        tables.Approvals.Update(approval with { State = next, LastSeq = context.Seq });
    }

    private static ApprovalRow Load(ApprovalId id, SessionRow session, JournalTables tables)
    {
        ApprovalRow approval = tables.Approvals.Find(id) ?? throw Reject.NotFound($"Approval {id}");
        OperationRules.Load(OperationOf(approval), session, tables);
        return approval;
    }

    /// <summary>The operation of an approval; a host-control approval has none and is refused on a session stream.</summary>
    private static OperationId OperationOf(ApprovalRow approval) =>
        approval.OperationId ?? throw Reject.Precondition($"Approval {approval.ApprovalId} is a host-control approval; it belongs on the stream its action changes.");

    private static void RequireEpoch(ApprovalRow approval, in EventContext context)
    {
        if (approval.Epoch != context.Epoch)
        {
            throw Reject.Authority(ErrorCodes.ApprovalFenced, $"Approval {approval.ApprovalId} belongs to writer epoch {approval.Epoch}.");
        }
    }

    /// <summary>
    /// A policy change voids every approval asked for under the policy before it, at the instant it commits
    /// (design spec §7.6, SI-08; revision 19, S-P3-24): an approval is granted and consumed only while its policy
    /// revision is the policy's own, read in this transaction. Required when appending; a journal written before
    /// the rule replays as it was written.
    /// </summary>
    private static void RequireCurrentPolicy(ApprovalRow approval, in EventContext context, JournalTables tables)
    {
        if (!context.Replaying && approval.PolicyRevision != PolicyRules.Load(tables).Revision)
        {
            throw Reject.Authority(ErrorCodes.ApprovalStale, $"The policy changed after approval {approval.ApprovalId} was requested.");
        }
    }

    /// <summary>Approve-then-swap is impossible: the approval must match the session's workspace and policy state now.</summary>
    private static void RequireCurrent(long workspaceMutationSeq, bool samePolicy, SessionRow session)
    {
        if (workspaceMutationSeq != session.WorkspaceMutationSeq || !samePolicy)
        {
            throw Reject.Authority(ErrorCodes.ApprovalStale, "The workspace or the policy changed after the approval was requested.");
        }
    }
}
