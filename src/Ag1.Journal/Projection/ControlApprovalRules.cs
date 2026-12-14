using Ag1.Contracts.Events;
using Ag1.Domain.Authority;
using Ag1.Domain.Errors;
using Ag1.Domain.Ids;
using Ag1.Domain.StateMachines;
using Ag1.Journal.Rows;
using Ag1.Journal.Storage;

namespace Ag1.Journal.Projection;

/// <summary>
/// Projection rules for host-control approvals (design spec P3.5 batch 3, S-P3-28, SI-11; plan revisions 23 to
/// 25): <c>workspace.grant</c>, <c>workspace.revoke</c> and <c>policy.set</c> are asked about on the stream they
/// change, and the approval is usable once, before its expiry, in its own epoch, only on that stream and only while
/// the policy is the one it was asked under.
/// </summary>
internal static class ControlApprovalRules
{
    /// <summary>Whether <paramref name="payload"/> is an approval event that may stand on a policy or workspace stream.</summary>
    public static bool Handles(EventPayload payload) =>
        payload is ApprovalControlRequested or ApprovalGranted or ApprovalDenied or ApprovalExpired or ApprovalVoided or ApprovalControlConsumed;

    /// <summary>
    /// Whether <paramref name="payload"/>, on a session stream, is an event of an owner decision's approval rather
    /// than of an operation's (schema 6, D9).
    /// </summary>
    public static bool HandlesOnSession(EventPayload payload, JournalTables tables) => payload switch
    {
        ApprovalControlRequested or ApprovalControlConsumed => true,
        ApprovalGranted granted => IsControl(granted.ApprovalId, tables),
        ApprovalDenied denied => IsControl(denied.ApprovalId, tables),
        ApprovalExpired expired => IsControl(expired.ApprovalId, tables),
        ApprovalVoided voided => IsControl(voided.ApprovalId, tables),
        _ => false,
    };

    private static bool IsControl(ApprovalId id, JournalTables tables) => tables.Approvals.Find(id) is { OperationId: null };

    public static void Apply(EventPayload payload, in EventContext context, JournalTables tables)
    {
        switch (payload)
        {
            case ApprovalControlRequested requested:
                Request(requested, context, tables);
                break;
            case ApprovalGranted granted:
                Grant(granted.ApprovalId, context, tables);
                break;
            case ApprovalDenied denied:
                End(denied.ApprovalId, ApprovalTrigger.Deny, context, tables);
                break;
            case ApprovalExpired expired:
                End(expired.ApprovalId, ApprovalTrigger.Expire, context, tables);
                break;
            case ApprovalVoided voided:
                End(voided.ApprovalId, ApprovalTrigger.Void, context, tables);
                break;
            case ApprovalControlConsumed consumed:
                Consume(consumed, context, tables);
                break;
            default:
                throw Reject.Precondition($"'{EventRegistry.DescriptorOf(payload).Type}' is not an approval event.");
        }
    }

    private static void Request(ApprovalControlRequested requested, in EventContext context, JournalTables tables)
    {
        if (ApprovalSubjects.StreamOf(requested.Subject) is not { } kind)
        {
            throw Reject.InvalidPayload($"'{requested.Subject}' is not a host-control subject.");
        }

        if (kind != context.Stream.Kind)
        {
            throw Reject.Precondition($"A '{requested.Subject}' approval belongs on the stream it changes, not on {context.Stream.Value}.");
        }

        if (tables.Approvals.Find(requested.ApprovalId) is not null)
        {
            throw Reject.AlreadyExists($"Approval {requested.ApprovalId}");
        }

        RequireWorkspaceState(requested.Subject, context, tables);
        RequireOpenSession(requested.Subject, context, tables);
        if (requested.PolicyRevision != PolicyRules.Load(tables).Revision)
        {
            throw Reject.Authority(ErrorCodes.ApprovalStale, "A host-control approval is asked under the policy in force.");
        }

        tables.Approvals.Insert(new ApprovalRow(
            requested.ApprovalId,
            OperationId: null,
            ApprovalState.Requested,
            requested.ActionDigest,
            WorkspaceMutationSeq: 0,
            requested.PolicyRevision,
            context.OccurredUtc,
            context.OccurredUtc + ApprovalMachine.RequestTimeToLive,
            GrantedUtc: null,
            GrantExpiresUtc: null,
            context.Epoch,
            context.Seq)
        {
            Subject = requested.Subject,
            Stream = context.Stream,
        });
    }

    private static void Grant(ApprovalId id, in EventContext context, JournalTables tables)
    {
        ApprovalRow approval = Load(id, context, tables);
        RequireEpoch(approval, context);
        ApprovalState next = Reject.Require(ApprovalMachine.Next(approval.State, ApprovalTrigger.Grant), $"approval {approval.State} + Grant");
        RequireCurrentPolicy(approval, tables);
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

    private static void Consume(ApprovalControlConsumed consumed, in EventContext context, JournalTables tables)
    {
        ApprovalRow approval = Load(consumed.ApprovalId, context, tables);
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

        if (consumed.ActionDigest != approval.ActionDigest)
        {
            throw Reject.Authority(ErrorCodes.ApprovalDigestMismatch, $"Approval {approval.ApprovalId} is for a different action.");
        }

        RequireCurrentPolicy(approval, tables);
        RequireWorkspaceState(approval.Subject, context, tables);
        if (!tables.Approvals.TryConsume(approval.ApprovalId, context.Epoch, context.Seq))
        {
            throw Reject.Authority(ErrorCodes.ApprovalAlreadyConsumed, $"Approval {approval.ApprovalId} could not be consumed.");
        }

        // A revoke's consumption stands alone, before the entries are removed, and a session mode's before the
        // session.created that names it (revision 26), and a secret's before the vault changes, the vault being no
        // projection (revision 91), and an uninstall's before it undoes anything (revision 124); an owner decision pays for exactly the decision its digest
        // names (schema 6, D9); the others pay for a change in their batch.
        if (context.Replaying || approval.Subject is ApprovalSubjects.WorkspaceRevoke or ApprovalSubjects.SessionMode or ApprovalSubjects.SecretSet or ApprovalSubjects.SecretDelete or ApprovalSubjects.HostUninstall)
        {
            return;
        }

        if (ApprovalSubjects.IsDecision(approval.Subject))
        {
            context.Batch.DecisionConsumed(approval.Subject, approval.ActionDigest);
        }
        else
        {
            context.Batch.ControlConsumed(approval.Subject);
        }
    }

    private static void End(ApprovalId id, ApprovalTrigger trigger, in EventContext context, JournalTables tables)
    {
        ApprovalRow approval = Load(id, context, tables);
        ApprovalState next = Reject.Require(ApprovalMachine.Next(approval.State, trigger), $"approval {approval.State} + {trigger}");
        tables.Approvals.Update(approval with { State = next, LastSeq = context.Seq });
    }

    /// <summary>A host-control approval, on the stream it was asked on.</summary>
    private static ApprovalRow Load(ApprovalId id, in EventContext context, JournalTables tables)
    {
        ApprovalRow approval = tables.Approvals.Find(id) ?? throw Reject.NotFound($"Approval {id}");
        if (approval.Stream is not { } stream || stream != context.Stream)
        {
            throw Reject.Precondition($"Approval {id} belongs to another stream than {context.Stream.Value}.");
        }

        return approval;
    }

    /// <summary>
    /// A grant is asked about a workspace that has no grant yet; a revoke, and a session's mode, about one whose
    /// grant is in force.
    /// </summary>
    private static void RequireWorkspaceState(string subject, in EventContext context, JournalTables tables)
    {
        if (subject is not (ApprovalSubjects.WorkspaceGrant or ApprovalSubjects.WorkspaceRevoke or ApprovalSubjects.SessionMode))
        {
            return;
        }

        if (!context.Stream.TryGetWorkspaceId(out WorkspaceId workspaceId))
        {
            throw Reject.Precondition("A workspace approval belongs on a workspace stream.");
        }

        WorkspaceGrantRow? grant = tables.WorkspaceGrants.Find(workspaceId);
        bool granting = string.Equals(subject, ApprovalSubjects.WorkspaceGrant, StringComparison.Ordinal);
        if (granting && grant is not null)
        {
            throw Reject.Precondition($"Workspace {workspaceId} has already been granted.");
        }

        if (!granting && grant is not { State: GrantState.Active })
        {
            throw Reject.Precondition($"Workspace {workspaceId} has no active grant.");
        }
    }

    /// <summary>An owner decision is asked on the stream of a session that exists and is not closed.</summary>
    private static void RequireOpenSession(string subject, in EventContext context, JournalTables tables)
    {
        if (!ApprovalSubjects.IsDecision(subject))
        {
            return;
        }

        if (!context.Stream.TryGetSessionId(out SessionId sessionId) || tables.Sessions.Find(sessionId) is not { State: not SessionState.Closed })
        {
            throw Reject.Precondition($"A '{subject}' approval is asked on the stream of a session that is not closed.");
        }
    }

    private static void RequireEpoch(ApprovalRow approval, in EventContext context)
    {
        if (approval.Epoch != context.Epoch)
        {
            throw Reject.Authority(ErrorCodes.ApprovalFenced, $"Approval {approval.ApprovalId} belongs to writer epoch {approval.Epoch}.");
        }
    }

    /// <summary>
    /// A policy change voids every host-control approval asked under the policy before it (revision 19, S-P3-24).
    /// Always required: no journal written before schema 5 holds a host-control approval.
    /// </summary>
    private static void RequireCurrentPolicy(ApprovalRow approval, JournalTables tables)
    {
        if (approval.PolicyRevision != PolicyRules.Load(tables).Revision)
        {
            throw Reject.Authority(ErrorCodes.ApprovalStale, $"The policy changed after approval {approval.ApprovalId} was requested.");
        }
    }
}
