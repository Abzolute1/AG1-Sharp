using Ag1.Domain.Errors;
using Ag1.Domain.Ids;
using Ag1.Domain.Primitives;

namespace Ag1.Domain.Authority;

/// <summary>
/// In-process proof that the user approved one action (design spec §6.4, layer 1). Usable once, before its
/// expiry, in the epoch that granted it, and only while the workspace and policy are exactly as they were when
/// the approval was requested. The durable <c>approvals</c> row is the second, crash-proof layer.
/// </summary>
[SingleUse]
public sealed class ApprovalGrant
{
    private int _consumed;

    private ApprovalGrant(
        ApprovalId id,
        OperationId operationId,
        Epoch epoch,
        ApprovalBinding binding,
        DateTimeOffset grantedUtc,
        DateTimeOffset expiresUtc)
    {
        Id = id;
        OperationId = operationId;
        Epoch = epoch;
        Binding = binding;
        GrantedUtc = grantedUtc;
        ExpiresUtc = expiresUtc;
    }

    /// <summary>The approval's identifier; the same as its <c>approvals</c> row.</summary>
    public ApprovalId Id { get; }

    /// <summary>The one operation this approval may authorise.</summary>
    public OperationId OperationId { get; }

    /// <summary>The writer epoch in which the approval was requested and granted.</summary>
    public Epoch Epoch { get; }

    /// <summary>What the user approved, and the state they approved it in.</summary>
    public ApprovalBinding Binding { get; }

    /// <summary>When the user answered.</summary>
    public DateTimeOffset GrantedUtc { get; }

    /// <summary>The instant from which the grant is no longer usable.</summary>
    public DateTimeOffset ExpiresUtc { get; }

    /// <summary>Whether <see cref="Consume"/> has been called, successfully or not.</summary>
    public bool IsConsumed => Volatile.Read(ref _consumed) != 0;

    /// <summary>Creates the in-process grant that mirrors an <c>approval.granted</c> event.</summary>
    /// <exception cref="ArgumentException">The expiry is not after the grant time.</exception>
    public static ApprovalGrant Grant(
        ApprovalId id,
        OperationId operationId,
        Epoch epoch,
        ApprovalBinding binding,
        DateTimeOffset grantedUtc,
        DateTimeOffset expiresUtc)
    {
        if (expiresUtc <= grantedUtc)
        {
            throw new ArgumentException("A grant must expire after it is given.", nameof(expiresUtc));
        }

        return new ApprovalGrant(id, operationId, epoch, binding, grantedUtc, expiresUtc);
    }

    /// <summary>
    /// Uses the grant. The grant gets exactly one attempt: the call that wins the flag also validates the epoch,
    /// the expiry, the action and the workspace and policy state, and a failed validation leaves the grant spent.
    /// </summary>
    /// <param name="currentEpoch">The writer epoch now.</param>
    /// <param name="current">The action about to run and the session's workspace and policy state now.</param>
    /// <param name="nowUtc">The time now.</param>
    /// <exception cref="AuthorityException">
    /// <see cref="ErrorCodes.ApprovalAlreadyConsumed"/>, <see cref="ErrorCodes.ApprovalFenced"/>,
    /// <see cref="ErrorCodes.ApprovalExpired"/>, <see cref="ErrorCodes.ApprovalDigestMismatch"/> or
    /// <see cref="ErrorCodes.ApprovalStale"/>.
    /// </exception>
    [Consumes]
    public void Consume(Epoch currentEpoch, ApprovalBinding current, DateTimeOffset nowUtc)
    {
        if (Interlocked.CompareExchange(ref _consumed, 1, 0) != 0)
        {
            throw new AuthorityException(ErrorCodes.ApprovalAlreadyConsumed, "The approval has already been used.");
        }

        if (currentEpoch != Epoch)
        {
            throw new AuthorityException(ErrorCodes.ApprovalFenced, "The approval was granted in an earlier writer epoch.");
        }

        if (nowUtc >= ExpiresUtc)
        {
            throw new AuthorityException(ErrorCodes.ApprovalExpired, "The approval has expired.");
        }

        if (current.ActionDigest != Binding.ActionDigest)
        {
            throw new AuthorityException(ErrorCodes.ApprovalDigestMismatch, "The approval is for a different action.");
        }

        if (current.WorkspaceMutationSeq != Binding.WorkspaceMutationSeq || current.PolicyRevision != Binding.PolicyRevision)
        {
            throw new AuthorityException(ErrorCodes.ApprovalStale, "The workspace or the policy changed after the approval was requested.");
        }
    }
}
