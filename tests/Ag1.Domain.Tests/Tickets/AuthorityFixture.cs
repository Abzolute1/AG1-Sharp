using Ag1.Domain.Authority;
using Ag1.Domain.Ids;
using Ag1.Domain.Primitives;
using Ag1.Testing;

namespace Ag1.Domain.Tests.Tickets;

/// <summary>Fixed values for ticket and grant tests.</summary>
internal static class AuthorityFixture
{
    public static readonly Epoch Epoch = new(3);
    public static readonly Sha256Digest Action = Sha256Digest.Compute("the approved action"u8);
    public static readonly Sha256Digest OtherAction = Sha256Digest.Compute("a different action"u8);
    public static readonly DateTimeOffset Issued = TestClock.Start;
    public static readonly DateTimeOffset Expires = TestClock.Start.AddSeconds(30);
    public static readonly ApprovalBinding Binding = new(Action, 7, new PolicyRevision(Sha256Digest.Compute("policy"u8)));

    public static AuthorityTicket NewTicket() =>
        AuthorityTicket.Issue(new TicketId(1), new OperationId(2), Epoch, Action, Issued, Expires);

    public static ApprovalGrant NewGrant() =>
        ApprovalGrant.Grant(new ApprovalId(1), new OperationId(2), Epoch, Binding, Issued, Expires);
}
