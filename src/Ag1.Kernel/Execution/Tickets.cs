using Ag1.Contracts.Events;
using Ag1.Domain.Authority;
using Ag1.Domain.Ids;
using Ag1.Kernel.Sessions;

namespace Ag1.Kernel.Execution;

/// <summary>Issues the ticket of an operation that has just been authorised (design spec §7.3.3 steps 2a and 3).</summary>
internal static class Tickets
{
    /// <summary>
    /// Appends <paramref name="authorization"/> followed by <c>ticket.issued</c> as one batch and returns the
    /// ticket, which is good for exactly this operation's action, in this writer epoch, for a short time. The scope keeps the
    /// monotonic timestamp of its issue, by which its use is judged (audit 2026-12-02 K10).
    /// </summary>
    public static async Task<AuthorityTicket> IssueAsync(ExecutionScope scope, OperationRecord operation, params EventPayload[] authorization)
    {
        TicketId id = TicketId.New(scope.Ports.Ids);
        DateTimeOffset now = scope.Ports.Time.GetUtcNow();
        long stamp = scope.Ports.Time.GetTimestamp();
        DateTimeOffset expires = now + scope.Options.TicketLifetime;
        await scope.Journal.AppendAsync([.. authorization, new TicketIssued(id, operation.Id, operation.ActionDigest, expires)]).ConfigureAwait(false);
        scope.Issued(id, stamp);
        return AuthorityTicket.Issue(id, operation.Id, scope.Journal.Epoch, operation.ActionDigest, now, expires);
    }

    /// <summary>
    /// The instant a ticket or a grant issued at <paramref name="issued"/> is judged at in this process: that time and the time
    /// elapsed since <paramref name="stamp"/> on the monotonic clock (audit 2026-12-02 K10). A change of the wall clock between
    /// issue and use neither lapses it early nor keeps it alive.
    /// </summary>
    public static DateTimeOffset Now(TimeProvider time, DateTimeOffset issued, long stamp) => issued + time.GetElapsedTime(stamp);
}
