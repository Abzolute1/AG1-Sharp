using Ag1.Contracts.Events;
using Ag1.Domain.Errors;
using Ag1.Domain.Ids;
using Ag1.Journal.Rows;
using Ag1.Journal.Storage;

namespace Ag1.Journal.Projection;

/// <summary>
/// Projection rules for the <c>lease.*</c> events (design spec P4.4 contract 6; plan revision 35,
/// design notes D6): a lease pins an artifact of the session for 1 to 1,440 minutes, at most
/// 16 at a time, a re-lease renews; the journal computes the expiry from the stamped time, refuses an expiry
/// before it, and refuses a turn while an active lease has passed it. A receipt releases the leases it cites
/// itself, in its own event.
/// </summary>
internal static class LeaseRules
{
    /// <summary>The most leases active at once in a session.</summary>
    public const int MaxActive = 16;

    /// <summary>The longest lease, in minutes.</summary>
    public const int MaxMinutes = 1_440;

    public static void Apply(EventPayload payload, SessionRow session, in EventContext context, JournalTables tables)
    {
        SessionRules.RequireActive(session, "The leases of");
        switch (payload)
        {
            case LeaseGranted granted:
                Grant(granted, session, context, tables);
                break;
            case LeaseReleased released:
                Release(released, session, context, tables);
                break;
        }
    }

    /// <summary>Refuses a turn of <paramref name="session"/> while one of its active leases has expired: expiry is evaluated at every admission.</summary>
    public static void RequireNoneExpired(SessionRow session, in EventContext context, JournalTables tables)
    {
        if (tables.Leases.CountExpired(session.SessionId, context.OccurredUtc) > 0)
        {
            throw Reject.Precondition($"An active lease of session {session.SessionId} has expired; it is released before the turn is admitted.");
        }
    }

    private static void Grant(LeaseGranted granted, SessionRow session, in EventContext context, JournalTables tables)
    {
        if (granted.Minutes is < 1 or > MaxMinutes)
        {
            throw Reject.InvalidPayload($"A lease lasts 1 to {MaxMinutes} minutes.");
        }

        if (tables.Artifacts.Find(granted.ArtifactId)?.SessionId != session.SessionId)
        {
            throw Reject.NotFound($"Artifact {granted.ArtifactId} of session {session.SessionId}");
        }

        LeaseRow? current = tables.Leases.Find(session.SessionId, granted.ArtifactId);
        if (current is not { Active: true } && tables.Leases.CountActive(session.SessionId) >= MaxActive)
        {
            throw new JournalException(ErrorCodes.ProjectionCapacity, $"Session {session.SessionId} holds {MaxActive} active leases already.");
        }

        tables.Leases.Write(new LeaseRow(
            session.SessionId,
            granted.ArtifactId,
            granted.Minutes,
            Active: true,
            Ended: null,
            ReleasedBy: null,
            context.Seq,
            context.OccurredUtc.AddMinutes(granted.Minutes),
            ClosedSeq: null));
    }

    private static void Release(LeaseReleased released, SessionRow session, in EventContext context, JournalTables tables)
    {
        LeaseRow lease = tables.Leases.Find(session.SessionId, released.ArtifactId) is { Active: true } active
            ? active
            : throw Reject.Precondition($"Artifact {released.ArtifactId} has no active lease in session {session.SessionId}.");
        switch (released.Reason)
        {
            case LeaseRelease.Released:
                break;
            case LeaseRelease.Expired when context.OccurredUtc >= lease.ExpiresUtc:
                break;
            case LeaseRelease.Expired:
                throw Reject.Precondition($"The lease of artifact {released.ArtifactId} expires at {lease.ExpiresUtc:O}, not before.");
            case LeaseRelease.Receipt:
                throw Reject.Precondition("A receipt releases the leases it cites in its own event.");
            default:
                throw Reject.InvalidPayload("A lease ends because it was released or because it expired.");
        }

        tables.Leases.Write(lease with { Active = false, Ended = released.Reason, ClosedSeq = context.Seq });
    }

    /// <summary>Ends the lease of <paramref name="artifactId"/> as released by <paramref name="receipt"/>, in the receipt's own event.</summary>
    public static void ReleaseByReceipt(ArtifactId artifactId, VerificationId receipt, SessionRow session, in EventContext context, JournalTables tables)
    {
        LeaseRow lease = tables.Leases.Find(session.SessionId, artifactId) is { Active: true } active
            ? active
            : throw Reject.Precondition($"Receipt {receipt} releases the lease of artifact {artifactId}, which is not active in session {session.SessionId}.");
        tables.Leases.Write(lease with { Active = false, Ended = LeaseRelease.Receipt, ReleasedBy = receipt, ClosedSeq = context.Seq });
    }
}
