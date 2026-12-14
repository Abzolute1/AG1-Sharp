using Ag1.Domain.Errors;
using Ag1.Domain.Ids;
using Ag1.Domain.Primitives;

namespace Ag1.Domain.Authority;

/// <summary>
/// In-process authority to start exactly one operation (design spec §6.4, layer 1). C# cannot stop a
/// reference from being copied, so single use is enforced at run time: the first <see cref="Consume"/> wins an
/// atomic flag and every later call fails. The durable <c>tickets</c> row is the second, crash-proof layer.
/// </summary>
[SingleUse]
public sealed class AuthorityTicket
{
    private int _consumed;

    private AuthorityTicket(
        TicketId id,
        OperationId operationId,
        Epoch epoch,
        Sha256Digest actionDigest,
        DateTimeOffset issuedUtc,
        DateTimeOffset expiresUtc)
    {
        Id = id;
        OperationId = operationId;
        Epoch = epoch;
        ActionDigest = actionDigest;
        IssuedUtc = issuedUtc;
        ExpiresUtc = expiresUtc;
    }

    /// <summary>The ticket's identifier; the same as its <c>tickets</c> row.</summary>
    public TicketId Id { get; }

    /// <summary>The one operation this ticket may start.</summary>
    public OperationId OperationId { get; }

    /// <summary>The writer epoch that issued the ticket.</summary>
    public Epoch Epoch { get; }

    /// <summary>The exact action the ticket authorises.</summary>
    public Sha256Digest ActionDigest { get; }

    /// <summary>When the ticket was issued.</summary>
    public DateTimeOffset IssuedUtc { get; }

    /// <summary>The instant from which the ticket is no longer usable.</summary>
    public DateTimeOffset ExpiresUtc { get; }

    /// <summary>Whether <see cref="Consume"/> has been called, successfully or not.</summary>
    public bool IsConsumed => Volatile.Read(ref _consumed) != 0;

    /// <summary>Creates the in-process ticket that mirrors a <c>ticket.issued</c> event.</summary>
    /// <exception cref="ArgumentException">The expiry is not after the issue time.</exception>
    public static AuthorityTicket Issue(
        TicketId id,
        OperationId operationId,
        Epoch epoch,
        Sha256Digest actionDigest,
        DateTimeOffset issuedUtc,
        DateTimeOffset expiresUtc)
    {
        if (expiresUtc <= issuedUtc)
        {
            throw new ArgumentException("A ticket must expire after it is issued.", nameof(expiresUtc));
        }

        return new AuthorityTicket(id, operationId, epoch, actionDigest, issuedUtc, expiresUtc);
    }

    /// <summary>
    /// Uses the ticket. The ticket gets exactly one attempt: the call that wins the flag also validates the
    /// epoch, the expiry and the action, and a failed validation leaves the ticket spent (fail closed).
    /// </summary>
    /// <exception cref="AuthorityException">
    /// <see cref="ErrorCodes.TicketAlreadyConsumed"/>, <see cref="ErrorCodes.TicketFenced"/>,
    /// <see cref="ErrorCodes.TicketExpired"/> or <see cref="ErrorCodes.TicketDigestMismatch"/>.
    /// </exception>
    [Consumes]
    public void Consume(Epoch currentEpoch, Sha256Digest actionDigest, DateTimeOffset nowUtc)
    {
        if (Interlocked.CompareExchange(ref _consumed, 1, 0) != 0)
        {
            throw new AuthorityException(ErrorCodes.TicketAlreadyConsumed, "The ticket has already been used.");
        }

        if (currentEpoch != Epoch)
        {
            throw new AuthorityException(ErrorCodes.TicketFenced, "The ticket was issued in an earlier writer epoch.");
        }

        if (nowUtc >= ExpiresUtc)
        {
            throw new AuthorityException(ErrorCodes.TicketExpired, "The ticket has expired.");
        }

        if (actionDigest != ActionDigest)
        {
            throw new AuthorityException(ErrorCodes.TicketDigestMismatch, "The ticket authorises a different action.");
        }
    }
}
