using Ag1.Domain.Ids;
using Ag1.Domain.Primitives;
using Ag1.Domain.StateMachines;

namespace Ag1.Kernel.Sessions;

/// <summary>One operation of a session as its events describe it.</summary>
internal sealed class OperationRecord
{
    public OperationRecord(OperationId id, string kind, Sha256Digest idempotencyKey, Sha256Digest actionDigest)
    {
        Id = id;
        Kind = kind;
        IdempotencyKey = idempotencyKey;
        ActionDigest = actionDigest;
    }

    public OperationId Id { get; }

    /// <summary>The tool's name, or the name followed by <c>.preview</c> for the dry run of a file change.</summary>
    public string Kind { get; }

    public Domain.Containment.ContainmentTier? Tier { get; init; }

    public Sha256Digest IdempotencyKey { get; }

    public Sha256Digest ActionDigest { get; }

    public OperationState State { get; set; } = OperationState.Proposed;

    /// <summary>What authorised the operation: a policy rule or an approval; null until it was authorised.</summary>
    public AuthorizationBasis? Basis { get; set; }

    public EffectCertainty Effect { get; set; } = EffectCertainty.None;

    /// <summary>The digest of the receipt, once the tool host has answered.</summary>
    public Sha256Digest? ResultDigest { get; set; }

    /// <summary>Why it was denied, voided or failed, as the event recorded it.</summary>
    public string? Reason { get; set; }

    /// <summary>The digest of the target file before the change, all zero when there was no file; null when the operation changes none.</summary>
    public Sha256Digest? TargetBefore { get; set; }

    /// <summary>The digest the change intends; set exactly when the operation changes a file.</summary>
    public Sha256Digest? TargetIntended { get; set; }

    /// <summary>Whether the effect of an interrupted or cancelled operation was looked up afterwards.</summary>
    public bool EffectResolved { get; set; }

    /// <summary>How the one undo of a write or an edit ended, <c>Completed</c> or <c>NotApplied</c>; null when it was never undone (plan revision 50, U7).</summary>
    public string? UndoOutcome { get; set; }

    /// <summary>Whether the operation recorded what it would do to a file, so that its effect can be read off the file later.</summary>
    public bool HasTargetEvidence => TargetIntended is not null;
}
