using Ag1.Contracts.Events;
using Ag1.Domain.Errors;
using Ag1.Domain.Ids;
using Ag1.Domain.Ports;
using Ag1.Domain.Primitives;
using Ag1.Domain.StateMachines;
using Ag1.Journal.Rows;
using Ag1.Journal.Tests.Support;
using Ag1.Testing.Journals;

namespace Ag1.Journal.Tests.Tickets.Durable;

/// <summary>
/// The <c>ticket.*</c> rows of design spec §7.3.4: the durable half of single use (§6.4, layer 2). A ticket
/// row can be consumed at most once, ever, and only in the same batch as the <c>op.started</c> it permits.
/// </summary>
public sealed class TicketTests : OpenJournalTest
{
    private static readonly Sha256Digest Action = SessionScript.DefaultAction;
    private static readonly Sha256Digest OtherAction = Sha256Digest.Compute("another action"u8);

    [Fact]
    public async Task Issuing_records_the_ticket_for_an_authorised_operation()
    {
        OperationId operation = await Session.ProposeAsync();
        await Session.AppendAsync(new OpAuthorized(operation, AuthorizationBasis.Policy));
        TicketId ticket = TicketId.New(Journal.Ids);
        DateTimeOffset expires = Journal.Clock.GetUtcNow().AddSeconds(45);

        await Session.AppendAsync(new TicketIssued(ticket, operation, Action, expires));

        Assert.Equal(
            new TicketRow(ticket, operation, Writer.Epoch, Action, Journal.Clock.GetUtcNow(), expires, null, null),
            await TicketAsync(ticket));
    }

    [Fact]
    public async Task Issuing_requires_an_authorised_operation_one_live_ticket_and_a_matching_action()
    {
        OperationId proposed = await Session.ProposeAsync();
        OperationId authorized = await Session.ProposeAsync();
        TicketId live = await Session.AuthorizeByPolicyAsync(authorized);
        DateTimeOffset expires = Journal.Clock.GetUtcNow().AddSeconds(60);
        TicketId fresh = TicketId.New(Journal.Ids);

        await RejectedAsync(ErrorCodes.PreconditionViolated, new TicketIssued(fresh, proposed, Action, expires));
        await RejectedAsync(ErrorCodes.PreconditionViolated, new TicketIssued(fresh, authorized, Action, expires));
        await RejectedAsync(ErrorCodes.EntityAlreadyExists, new TicketIssued(live, authorized, Action, expires));
        await RejectedAsync(ErrorCodes.EntityNotFound, new TicketIssued(fresh, new OperationId(3), Action, expires));

        await Session.AppendAsync(new TicketVoided(live, VoidReason.OperationCancelled));
        await RejectedAsync(ErrorCodes.TicketDigestMismatch, new TicketIssued(fresh, authorized, OtherAction, expires));
        await RejectedAsync(ErrorCodes.PayloadInvalid, new TicketIssued(fresh, authorized, Action, Journal.Clock.GetUtcNow()));

        await Session.AppendAsync(new TicketIssued(fresh, authorized, Action, expires));
        JournalAssert.Valid(Journal);
    }

    [Fact]
    public async Task Replay_a_consumed_ticket_cannot_be_consumed_again()
    {
        OperationId operation = await Session.ProposeAsync();
        TicketId ticket = await Session.AuthorizeByPolicyAsync(operation);
        await Session.StartAsync(operation, ticket);

        Ag1Exception error = await RejectedAsync(
            ErrorCodes.TicketAlreadyConsumed,
            new TicketConsumed(ticket, operation, Action),
            new OpStarted(operation, ticket));

        Assert.IsType<AuthorityException>(error);
        Assert.Equal(ErrorClass.Policy, error.Class);
        JournalAssert.Valid(Journal);
    }

    [Fact]
    public async Task A_ticket_cannot_start_an_operation_twice_even_after_it_settled()
    {
        OperationId operation = await Session.ProposeAsync();
        TicketId ticket = await Session.AuthorizeByPolicyAsync(operation);
        await Session.StartAsync(operation, ticket);
        await Session.SucceedAsync(operation);

        await RejectedAsync(ErrorCodes.TicketAlreadyConsumed, new TicketConsumed(ticket, operation, Action), new OpStarted(operation, ticket));
    }

    [Fact]
    public async Task Consumption_requires_the_tickets_own_operation_and_action()
    {
        OperationId operation = await Session.ProposeAsync();
        TicketId ticket = await Session.AuthorizeByPolicyAsync(operation);
        OperationId other = await Session.ProposeAsync();
        await Session.AuthorizeByPolicyAsync(other);

        await RejectedAsync(ErrorCodes.TicketDigestMismatch, new TicketConsumed(ticket, operation, OtherAction), new OpStarted(operation, ticket));
        await RejectedAsync(ErrorCodes.PreconditionViolated, new TicketConsumed(ticket, other, Action), new OpStarted(other, ticket));
        await RejectedAsync(ErrorCodes.PreconditionViolated, new TicketConsumed(ticket, operation, Action));
        await RejectedAsync(ErrorCodes.EntityNotFound, new TicketConsumed(new TicketId(12), operation, Action), new OpStarted(operation, ticket));

        Assert.Null((await TicketAsync(ticket)).ConsumedSeq);
        JournalAssert.Valid(Journal);
    }

    [Fact]
    public async Task Voiding_makes_a_ticket_unusable_and_is_itself_single_use()
    {
        OperationId operation = await Session.ProposeAsync();
        TicketId ticket = await Session.AuthorizeByPolicyAsync(operation);

        AppendReceipt receipt = await Session.AppendAsync(new TicketVoided(ticket, VoidReason.OperationCancelled));

        Assert.Equal(receipt.LastSeq, (await TicketAsync(ticket)).VoidedSeq);
        await RejectedAsync(ErrorCodes.TicketVoided, new TicketVoided(ticket, VoidReason.OperationCancelled));
        await RejectedAsync(ErrorCodes.TicketVoided, new TicketConsumed(ticket, operation, Action), new OpStarted(operation, ticket));
        JournalAssert.Valid(Journal);
    }

    [Fact]
    public async Task A_consumed_ticket_cannot_be_voided()
    {
        OperationId operation = await Session.ProposeAsync();
        TicketId ticket = await Session.AuthorizeByPolicyAsync(operation);
        await Session.StartAsync(operation, ticket);

        await RejectedAsync(ErrorCodes.TicketAlreadyConsumed, new TicketVoided(ticket, VoidReason.OperationCancelled));
        await RejectedAsync(ErrorCodes.EntityNotFound, new TicketVoided(new TicketId(99), VoidReason.OperationCancelled));
    }

    [Fact]
    public async Task After_a_void_a_new_ticket_can_be_issued_and_used()
    {
        OperationId operation = await Session.ProposeAsync();
        TicketId first = await Session.AuthorizeByPolicyAsync(operation);
        await Session.AppendAsync(new TicketVoided(first, VoidReason.OperationCancelled));
        TicketId second = TicketId.New(Journal.Ids);
        await Session.AppendAsync(new TicketIssued(second, operation, Action, Journal.Clock.GetUtcNow().AddSeconds(60)));

        await RejectedAsync(ErrorCodes.TicketVoided, new TicketConsumed(first, operation, Action), new OpStarted(operation, first));
        await Session.StartAsync(operation, second);

        Assert.Equal(OperationState.Started, (await OperationAsync(operation)).State);
        JournalAssert.Valid(Journal);
    }
}
