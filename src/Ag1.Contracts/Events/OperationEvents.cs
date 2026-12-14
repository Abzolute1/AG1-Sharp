using Ag1.Domain.Containment;
using Ag1.Domain.Ids;
using Ag1.Domain.Primitives;
using Ag1.Domain.StateMachines;

namespace Ag1.Contracts.Events;

/// <summary><c>op.proposed</c>: an operation exists; nothing is permitted yet.</summary>
/// <param name="OperationId">The new operation.</param>
/// <param name="Kind">What executes it (a short lowercase token such as <c>tool</c>).</param>
/// <param name="IdempotencyKey">Unique per logical request; re-proposing the same key returns the original.</param>
/// <param name="ActionDigest">The exact action; approvals and tickets must match it.</param>
/// <param name="Tier">
/// The tier the operation will run in (journal schema 6, plan revision 35; an optional member of ADR-14). Required
/// while the session's goal is being planned, when it must be the read-only tier.
/// </param>
public sealed record OpProposed(
    OperationId OperationId,
    string Kind,
    Sha256Digest IdempotencyKey,
    Sha256Digest ActionDigest,
    ContainmentTier? Tier = null) : EventPayload;

/// <summary><c>op.approval_required</c>: policy decided to ask the user.</summary>
public sealed record OpApprovalRequired(OperationId OperationId) : EventPayload;

/// <summary><c>op.authorized</c>: permitted by a policy rule, or by an approval consumed in the same batch.</summary>
/// <param name="OperationId">The operation.</param>
/// <param name="Basis">What permitted it.</param>
/// <param name="ApprovalId">The consumed approval; present exactly when the basis is <c>Approval</c>.</param>
public sealed record OpAuthorized(
    OperationId OperationId,
    AuthorizationBasis Basis,
    ApprovalId? ApprovalId = null) : EventPayload;

/// <summary><c>op.denied</c>.</summary>
/// <param name="OperationId">The operation.</param>
/// <param name="Reason">A reason code; never free text from the model.</param>
public sealed record OpDenied(OperationId OperationId, string Reason) : EventPayload;

/// <summary><c>op.expired</c>: its approval timed out.</summary>
public sealed record OpExpired(OperationId OperationId) : EventPayload;

/// <summary><c>op.voided</c>: its authority was withdrawn before it started.</summary>
public sealed record OpVoided(OperationId OperationId, VoidReason Reason) : EventPayload;

/// <summary>
/// <c>op.started</c>: committed, together with <c>ticket.consumed</c>, before any request leaves the host.
/// </summary>
/// <param name="OperationId">The operation.</param>
/// <param name="TicketId">The ticket consumed in the same batch.</param>
/// <param name="TargetBefore">For a file write: the target's digest before the write.</param>
/// <param name="TargetIntended">For a file write: the digest the write intends to produce.</param>
public sealed record OpStarted(
    OperationId OperationId,
    TicketId TicketId,
    Sha256Digest? TargetBefore = null,
    Sha256Digest? TargetIntended = null) : EventPayload;

/// <summary><c>op.succeeded</c>.</summary>
/// <param name="OperationId">The operation.</param>
/// <param name="ResultDigest">The digest of the receipt; settling again with the same digest is a no-op.</param>
/// <param name="Effect"><c>None</c> or <c>Committed</c>, taken from the receipt.</param>
public sealed record OpSucceeded(OperationId OperationId, Sha256Digest ResultDigest, EffectCertainty Effect) : EventPayload;

/// <summary><c>op.failed</c>.</summary>
/// <param name="OperationId">The operation.</param>
/// <param name="ResultDigest">The digest of the error receipt; settling again with the same digest is a no-op.</param>
/// <param name="Effect">What is known about the side effect.</param>
/// <param name="ErrorCode">The stable error code, <c>AG1-&lt;AREA&gt;-&lt;nnn&gt;</c>.</param>
public sealed record OpFailed(
    OperationId OperationId,
    Sha256Digest ResultDigest,
    EffectCertainty Effect,
    string ErrorCode) : EventPayload;

/// <summary><c>op.cancelled</c>.</summary>
/// <param name="OperationId">The operation.</param>
/// <param name="Effect"><c>None</c>, or <c>Unknown</c> when it was cancelled after it had started.</param>
public sealed record OpCancelled(OperationId OperationId, EffectCertainty Effect) : EventPayload;

/// <summary><c>op.interrupted</c>: the host died while the operation was started. Appended by recovery.</summary>
public sealed record OpInterrupted(OperationId OperationId, EffectCertainty Effect) : EventPayload;

/// <summary>
/// <c>op.effect_resolved</c>: evidence settled whether an interrupted or cancelled operation took effect.
/// </summary>
/// <param name="OperationId">The operation.</param>
/// <param name="Effect"><c>None</c> or <c>Committed</c>.</param>
/// <param name="ObservedDigest">The target digest that was observed, when the evidence is a digest.</param>
public sealed record OpEffectResolved(
    OperationId OperationId,
    EffectCertainty Effect,
    Sha256Digest? ObservedDigest = null) : EventPayload;
