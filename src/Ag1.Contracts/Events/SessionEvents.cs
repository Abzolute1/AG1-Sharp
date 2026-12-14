using Ag1.Domain.Authority;
using Ag1.Domain.Ids;
using Ag1.Domain.Policy;
using Ag1.Domain.StateMachines;

namespace Ag1.Contracts.Events;

// The session is identified by the stream the event is appended to, so no payload repeats the session id.

/// <summary><c>session.created</c>: the first event of a session stream.</summary>
/// <param name="WorkspaceId">The workspace the session works in.</param>
/// <param name="PolicyRevision">The policy in force when the session started.</param>
/// <param name="Mode">
/// The session's own mode, kept for its life; null when it follows the policy's mode at each admission (plan
/// revision 19, B-P3-07; an optional member of ADR-14).
/// </param>
/// <param name="ModeApprovalId">
/// For a mode looser than the policy's, the consumed <c>session.mode</c> approval that allowed it (revision 26).
/// </param>
/// <param name="ParentSessionId">For a subagent's session, its parent session (journal schema 6, D8; an optional member of ADR-14).</param>
/// <param name="SubagentId">For a subagent's session, the subagent it runs (schema 6, D8).</param>
public sealed record SessionCreated(
    WorkspaceId WorkspaceId,
    PolicyRevision PolicyRevision,
    SessionMode? Mode = null,
    ApprovalId? ModeApprovalId = null,
    SessionId? ParentSessionId = null,
    SubagentId? SubagentId = null) : EventPayload;

/// <summary><c>session.suspended</c>.</summary>
public sealed record SessionSuspended(SuspendReason Reason) : EventPayload;

/// <summary><c>session.resumed</c>: an explicit user command resumed the session.</summary>
public sealed record SessionResumed : EventPayload;

/// <summary><c>session.closed</c>.</summary>
public sealed record SessionClosed : EventPayload;

/// <summary><c>session.workspace_mutated</c>: the workspace changed; every approval requested before this is now stale.</summary>
/// <param name="OperationId">The operation that changed the workspace, when one did.</param>
public sealed record SessionWorkspaceMutated(OperationId? OperationId = null) : EventPayload;

/// <summary><c>session.policy_changed</c>: the policy changed; every approval requested before this is now stale.</summary>
public sealed record SessionPolicyChanged(PolicyRevision PolicyRevision) : EventPayload;

/// <summary>
/// <c>session.mode_changed</c> (2026-12-03): the session's access level changed while it lives; it counts from the session's next
/// action. A level looser than the policy's carries, like <see cref="SessionCreated"/>, the consumed <c>session.mode</c> approval
/// that allowed it.
/// </summary>
/// <param name="Mode">The session's own level from now on; null to follow the policy's again.</param>
/// <param name="ModeApprovalId">For a level looser than the policy's, the consumed approval that allowed it.</param>
public sealed record SessionModeChanged(SessionMode? Mode = null, ApprovalId? ModeApprovalId = null) : EventPayload;
