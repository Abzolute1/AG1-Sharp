using Ag1.Contracts.Events;
using Ag1.Domain.Authority;
using Ag1.Domain.Errors;
using Ag1.Domain.Ids;
using Ag1.Domain.Policy;
using Ag1.Domain.Primitives;
using Ag1.Domain.StateMachines;
using Ag1.Journal.Rows;
using Ag1.Journal.Storage;

namespace Ag1.Journal.Projection;

/// <summary>Projection rules for <c>session.*</c> events (design spec §7.3.4).</summary>
internal static class SessionRules
{
    public static SessionRow Create(SessionCreated created, SessionId id, in EventContext context, JournalTables tables)
    {
        if (tables.Sessions.Find(id) is not null)
        {
            throw Reject.AlreadyExists($"Session {id}");
        }

        if (!context.Replaying)
        {
            RequireModeAllowed(created, id, context, tables);
        }

        SubagentRules.OnChildCreated(created, id, tables);

        var row = new SessionRow(
            id,
            created.WorkspaceId,
            SessionState.Active,
            WorkspaceMutationSeq: 0,
            created.PolicyRevision,
            context.Epoch,
            context.Seq,
            context.Seq,
            Mode: created.Mode,
            ParentSessionId: created.ParentSessionId,
            SubagentId: created.SubagentId);
        tables.Sessions.Insert(row);
        return row;
    }

    /// <summary>
    /// A session's own mode (revision 19, B-P3-07): one looser than the policy's in force is allowed only with the
    /// consumed <c>session.mode</c> approval of this session, workspace and mode, asked on the workspace's stream
    /// under the policy in force (revision 26). A stricter mode, or the policy's own, needs none.
    /// </summary>
    private static void RequireModeAllowed(SessionCreated created, SessionId id, in EventContext context, JournalTables tables) =>
        RequireModeAllowed(created.Mode, created.ModeApprovalId, id, created.WorkspaceId, context, tables);

    /// <summary>
    /// A level a session takes on (at its creation or later, 2026-12-03): one looser than the policy's in force needs the consumed
    /// <c>session.mode</c> approval of exactly this session, workspace, level and policy.
    /// </summary>
    private static void RequireModeAllowed(SessionMode? wanted, ApprovalId? approvalId, SessionId id, WorkspaceId workspaceId, in EventContext context, JournalTables tables)
    {
        if (wanted is not { } mode)
        {
            return;
        }

        if (!SessionModes.IsKnown(mode))
        {
            throw Reject.InvalidPayload("A session's mode is standard, full access, locked down (interactive), autonomous or read-only.");
        }

        PolicyDocument policy = PolicyRules.Load(tables);
        if (!SessionModes.IsLooser(mode, policy.Mode))
        {
            return;
        }

        ApprovalRow? approval = approvalId is { } named ? tables.Approvals.Find(named) : null;
        bool allowed = approval is { State: ApprovalState.Consumed, Subject: ApprovalSubjects.SessionMode }
            && approval.Stream == StreamId.ForWorkspace(workspaceId)
            && approval.Epoch == context.Epoch
            && approval.PolicyRevision == policy.Revision
            && approval.ActionDigest == ControlDigests.ModeForSession(id, workspaceId, mode, approval.PolicyRevision);
        if (!allowed)
        {
            throw Reject.Authority(ErrorCodes.ActionDenied, $"Session {id} may have the mode {mode}, looser than the policy's, only with the owner's approval of exactly that.");
        }
    }

    /// <summary>
    /// <c>session.mode_changed</c> (2026-12-03): a session that is not closed takes another level, under the same rule as at its
    /// creation. A child's level is its parent's and is not changed on its own.
    /// </summary>
    public static SessionRow ModeChanged(SessionModeChanged changed, SessionRow session, in EventContext context, JournalTables tables)
    {
        if (session.State == SessionState.Closed || session.ParentSessionId is not null)
        {
            throw Reject.Precondition($"The access level of session {session.SessionId} cannot change: it is closed, or a subagent's.");
        }

        if (!context.Replaying)
        {
            RequireModeAllowed(changed.Mode, changed.ModeApprovalId, session.SessionId, session.WorkspaceId, context, tables);
        }

        return session with { Mode = changed.Mode };
    }

    public static SessionRow Transition(SessionRow session, SessionTrigger trigger) =>
        session with { State = Reject.Require(SessionMachine.Next(session.State, trigger), $"session {session.State} + {trigger}") };

    public static SessionRow WorkspaceMutated(SessionWorkspaceMutated mutated, SessionRow session, JournalTables tables)
    {
        RequireActive(session, "The workspace of");
        if (mutated.OperationId is { } operationId)
        {
            OperationRules.Load(operationId, session, tables);
        }

        return session with { WorkspaceMutationSeq = checked(session.WorkspaceMutationSeq + 1) };
    }

    public static SessionRow PolicyChanged(SessionPolicyChanged changed, SessionRow session)
    {
        RequireActive(session, "The policy of");
        return session with { PolicyRevision = changed.PolicyRevision };
    }

    public static void RequireActive(SessionRow session, string subject)
    {
        if (session.State != SessionState.Active)
        {
            throw Reject.Precondition($"{subject} session {session.SessionId} cannot change while it is {session.State}.");
        }
    }
}
