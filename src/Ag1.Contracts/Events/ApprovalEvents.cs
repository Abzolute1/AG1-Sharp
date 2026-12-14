using Ag1.Domain.Authority;
using Ag1.Domain.Ids;
using Ag1.Domain.Primitives;
using Ag1.Domain.StateMachines;

namespace Ag1.Contracts.Events;

/// <summary>
/// <c>approval.requested</c>: the user is being asked. The request records the workspace and policy state it was
/// made in; if either changes, the approval can never be consumed.
/// </summary>
public sealed record ApprovalRequested(
    ApprovalId ApprovalId,
    OperationId OperationId,
    Sha256Digest ActionDigest,
    long WorkspaceMutationSeq,
    PolicyRevision PolicyRevision) : EventPayload;

/// <summary><c>approval.granted</c>: the user said yes; the grant is usable for 30 seconds.</summary>
/// <param name="ApprovalId">The approval.</param>
/// <param name="ForSession">
/// True when the yes to a full-rights question also covers every later one of the session (2026-12-03); absent otherwise and in
/// every event written before (an optional member of ADR-14).
/// </param>
/// <param name="Site">
/// With <paramref name="ForSession"/>, for a web fetch's question in Standard: the site (origin) the yes allows for the rest of the
/// session (2026-12-03); absent otherwise, and then the yes covers later full-rights questions.
/// </param>
/// <param name="Small">
/// True when the owner approved from the small card (the setting "Approval cards: Small", 2026-12-13): the answer showed fewer of the
/// question's fields in full than it had; absent when every field was shown in full, and in every event written before (an optional
/// member of ADR-14, as <paramref name="Site"/> was).
/// </param>
public sealed record ApprovalGranted(ApprovalId ApprovalId, bool? ForSession = null, string? Site = null, bool? Small = null) : EventPayload;

/// <summary><c>approval.denied</c>: the user said no.</summary>
public sealed record ApprovalDenied(ApprovalId ApprovalId) : EventPayload;

/// <summary><c>approval.expired</c>: the request or the grant timed out.</summary>
public sealed record ApprovalExpired(ApprovalId ApprovalId) : EventPayload;

/// <summary><c>approval.voided</c>.</summary>
public sealed record ApprovalVoided(ApprovalId ApprovalId, VoidReason Reason) : EventPayload;

/// <summary>
/// <c>approval.consumed</c>: the approval is used, once, in the same batch as the <c>op.authorized</c> it permits.
/// </summary>
public sealed record ApprovalConsumed(ApprovalId ApprovalId, OperationId OperationId, Sha256Digest ActionDigest) : EventPayload;

/// <summary>
/// <c>approval.control_requested</c>: the owner is being asked about a host-control action (plan revision 19,
/// S-P3-28; revisions 23 and 24), on the stream that action changes: the policy stream or a workspace stream.
/// </summary>
/// <param name="ApprovalId">The approval.</param>
/// <param name="Subject">What is asked about: <c>workspace.grant</c>, <c>workspace.revoke</c> or <c>policy.set</c>.</param>
/// <param name="ActionDigest">The digest of the action as shown: its canonical form for the subject.</param>
/// <param name="PolicyRevision">The policy's revision when it was asked.</param>
public sealed record ApprovalControlRequested(ApprovalId ApprovalId, string Subject, Sha256Digest ActionDigest, PolicyRevision PolicyRevision) : EventPayload;

/// <summary><c>approval.control_consumed</c>: a host-control approval is used, once, in the batch that applies its action.</summary>
/// <param name="ApprovalId">The approval.</param>
/// <param name="ActionDigest">The digest of the action applied, which must be the one shown.</param>
public sealed record ApprovalControlConsumed(ApprovalId ApprovalId, Sha256Digest ActionDigest) : EventPayload;
