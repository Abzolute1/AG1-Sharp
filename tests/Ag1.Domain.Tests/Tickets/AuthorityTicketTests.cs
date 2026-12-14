using Ag1.Domain.Authority;
using Ag1.Domain.Errors;
using Ag1.Domain.Ids;
using Ag1.Domain.Primitives;

namespace Ag1.Domain.Tests.Tickets;

public sealed class AuthorityTicketTests
{
    [Fact]
    public async Task Sixty_four_threads_racing_consume_yield_exactly_one_success()
    {
        for (int round = 0; round < 100; round++)
        {
            var race = new ConsumeRace(AuthorityFixture.NewTicket());

            await race.RunAsync(threads: 64);

            Assert.Equal(1, race.Successes);
            Assert.Equal(63, race.AlreadyConsumed);
        }
    }

    [Fact]
    public void A_valid_ticket_is_consumed_once()
    {
        var custody = new Custody<AuthorityTicket>(AuthorityFixture.NewTicket());
        Assert.False(custody.Held.IsConsumed);

        custody.Held.Consume(AuthorityFixture.Epoch, AuthorityFixture.Action, AuthorityFixture.Expires.AddTicks(-1));

        Assert.True(custody.Held.IsConsumed);
    }

    [Fact]
    public void A_second_consume_fails_with_already_consumed()
    {
        AuthorityException error = Assert.Throws<AuthorityException>(static () =>
        {
            var custody = new Custody<AuthorityTicket>(AuthorityFixture.NewTicket());
            custody.Held.Consume(AuthorityFixture.Epoch, AuthorityFixture.Action, AuthorityFixture.Issued);
            custody.Held.Consume(AuthorityFixture.Epoch, AuthorityFixture.Action, AuthorityFixture.Issued);
        });

        Assert.Equal(ErrorCodes.TicketAlreadyConsumed, error.Code);
        Assert.Equal(ErrorClass.Policy, error.Class);
    }

    [Fact]
    public void An_expired_ticket_fails_with_ticket_expired()
    {
        AuthorityException atExpiry = Assert.Throws<AuthorityException>(static () =>
            AuthorityFixture.NewTicket().Consume(AuthorityFixture.Epoch, AuthorityFixture.Action, AuthorityFixture.Expires));
        AuthorityException later = Assert.Throws<AuthorityException>(static () =>
            AuthorityFixture.NewTicket().Consume(AuthorityFixture.Epoch, AuthorityFixture.Action, AuthorityFixture.Expires.AddHours(1)));

        Assert.Equal(ErrorCodes.TicketExpired, atExpiry.Code);
        Assert.Equal(ErrorCodes.TicketExpired, later.Code);
    }

    [Fact]
    public void A_ticket_from_an_older_epoch_fails_with_ticket_fenced()
    {
        AuthorityException error = Assert.Throws<AuthorityException>(static () =>
            AuthorityFixture.NewTicket().Consume(AuthorityFixture.Epoch.Next(), AuthorityFixture.Action, AuthorityFixture.Issued));

        Assert.Equal(ErrorCodes.TicketFenced, error.Code);
        Assert.Equal(ErrorClass.Fenced, error.Class);
    }

    [Fact]
    public void A_different_action_fails_with_digest_mismatch()
    {
        AuthorityException error = Assert.Throws<AuthorityException>(static () =>
            AuthorityFixture.NewTicket().Consume(AuthorityFixture.Epoch, AuthorityFixture.OtherAction, AuthorityFixture.Issued));

        Assert.Equal(ErrorCodes.TicketDigestMismatch, error.Code);
    }

    [Fact]
    public void A_failed_attempt_spends_the_ticket()
    {
        AuthorityException error = Assert.Throws<AuthorityException>(static () =>
        {
            var custody = new Custody<AuthorityTicket>(AuthorityFixture.NewTicket());
            try
            {
                custody.Held.Consume(AuthorityFixture.Epoch, AuthorityFixture.OtherAction, AuthorityFixture.Issued);
            }
            catch (AuthorityException mismatch) when (mismatch.Code == ErrorCodes.TicketDigestMismatch)
            {
                custody.Held.Consume(AuthorityFixture.Epoch, AuthorityFixture.Action, AuthorityFixture.Issued);
            }
        });

        Assert.Equal(ErrorCodes.TicketAlreadyConsumed, error.Code);
    }

    [Fact]
    public void A_ticket_must_expire_after_it_is_issued() =>
        Assert.Throws<ArgumentException>(static () => AuthorityTicket.Issue(
            new TicketId(1),
            new OperationId(2),
            AuthorityFixture.Epoch,
            AuthorityFixture.Action,
            AuthorityFixture.Issued,
            AuthorityFixture.Issued));

    [Fact]
    public void A_ticket_exposes_what_it_authorises()
    {
        AuthorityTicket ticket = AuthorityFixture.NewTicket();

        Assert.Equal(new TicketId(1), ticket.Id);
        Assert.Equal(new OperationId(2), ticket.OperationId);
        Assert.Equal(new Epoch(3), ticket.Epoch);
        Assert.Equal(AuthorityFixture.Action, ticket.ActionDigest);
        Assert.Equal(AuthorityFixture.Issued, ticket.IssuedUtc);
        Assert.Equal(AuthorityFixture.Expires, ticket.ExpiresUtc);
    }

    [Fact]
    public void The_type_cannot_be_copied_or_constructed_from_outside()
    {
        Type type = typeof(AuthorityTicket);

        Assert.True(type.IsSealed);
        Assert.Empty(type.GetConstructors());
        Assert.DoesNotContain(typeof(ICloneable), type.GetInterfaces());
        Assert.NotNull(Attribute.GetCustomAttribute(type, typeof(SingleUseAttribute)));
        Assert.NotNull(Attribute.GetCustomAttribute(type.GetMethod(nameof(AuthorityTicket.Consume))!, typeof(ConsumesAttribute)));
    }

}
