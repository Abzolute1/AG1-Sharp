using Ag1.Contracts.Events;
using Ag1.Domain.Authority;
using Ag1.Domain.Errors;
using Ag1.Domain.Ids;
using Ag1.Domain.Primitives;
using Ag1.Domain.StateMachines;
using Ag1.Journal.Rows;
using Ag1.Journal.Tests.Support;
using Ag1.Testing.Journals;

namespace Ag1.Journal.Tests.Tickets.Durable;

/// <summary>
/// The second-stage authority check (AC-1.26): a ticket that was valid when it was minted but has expired, been
/// fenced by a new epoch, or been voided by the time its <c>ticket.consumed</c> is appended is rejected by the
/// journal, whatever the in-memory object says.
/// </summary>
public sealed class RecheckTests : OpenJournalTest
{
    private static readonly Sha256Digest Action = SessionScript.DefaultAction;

    [Fact]
    public async Task A_ticket_that_expired_before_its_consumption_is_appended_is_rejected()
    {
        (OperationId operation, TicketCustody custody) = await MintAsync(TimeSpan.FromSeconds(10));
        Journal.Clock.Advance(TimeSpan.FromSeconds(10));

        Ag1Exception error = await RejectedAsync(
            ErrorCodes.TicketExpired,
            new TicketConsumed(custody.Ticket.Id, operation, Action),
            new OpStarted(operation, custody.Ticket.Id));

        Assert.Equal(ErrorClass.Policy, error.Class);
        Assert.False(custody.Ticket.IsConsumed);
        Assert.Equal(OperationState.Authorized, (await OperationAsync(operation)).State);
    }

    [Fact]
    public async Task One_tick_before_expiry_the_ticket_is_still_good()
    {
        (OperationId operation, TicketCustody custody) = await MintAsync(TimeSpan.FromSeconds(10));
        Journal.Clock.Advance(TimeSpan.FromSeconds(10) - TimeSpan.FromTicks(1));

        await Session.StartAsync(operation, custody.Ticket.Id);

        Assert.Equal(OperationState.Started, (await OperationAsync(operation)).State);
    }

    [Fact]
    public async Task A_ticket_fenced_by_a_new_epoch_is_rejected()
    {
        (OperationId operation, TicketCustody custody) = await MintAsync(TimeSpan.FromHours(1));

        await ReopenAsync();
        await Session.AppendAsync(new SessionResumed());

        Ag1Exception error = await RejectedAsync(
            ErrorCodes.TicketFenced,
            new TicketConsumed(custody.Ticket.Id, operation, Action),
            new OpStarted(operation, custody.Ticket.Id));

        Assert.Equal(ErrorClass.Fenced, error.Class);
        Assert.False(custody.Ticket.IsConsumed);
        Assert.True(custody.Ticket.Epoch < Writer.Epoch);
        TicketRow row = await TicketAsync(custody.Ticket.Id);
        Assert.Null(row.ConsumedSeq);
        Assert.NotNull(row.VoidedSeq);
        Assert.Equal(OperationState.Voided, (await OperationAsync(operation)).State);
    }

    [Fact]
    public async Task A_ticket_voided_after_it_was_minted_is_rejected()
    {
        (OperationId operation, TicketCustody custody) = await MintAsync(TimeSpan.FromHours(1));
        await Session.AppendAsync(new TicketVoided(custody.Ticket.Id, VoidReason.OperationCancelled));

        await RejectedAsync(
            ErrorCodes.TicketVoided,
            new TicketConsumed(custody.Ticket.Id, operation, Action),
            new OpStarted(operation, custody.Ticket.Id));

        Assert.False(custody.Ticket.IsConsumed);
    }

    [Fact]
    public async Task A_ticket_whose_operation_was_cancelled_cannot_start_it()
    {
        (OperationId operation, TicketCustody custody) = await MintAsync(TimeSpan.FromHours(1));
        await Session.AppendAsync(new OpCancelled(operation, EffectCertainty.None));

        await RejectedAsync(
            ErrorCodes.IllegalTransition,
            new TicketConsumed(custody.Ticket.Id, operation, Action),
            new OpStarted(operation, custody.Ticket.Id));

        Assert.Null((await TicketAsync(custody.Ticket.Id)).ConsumedSeq);
    }

    [Fact]
    public async Task Both_layers_agree_on_a_valid_ticket()
    {
        (OperationId operation, TicketCustody custody) = await MintAsync(TimeSpan.FromSeconds(10));

        custody.Ticket.Consume(Writer.Epoch, Action, Journal.Clock.GetUtcNow());
        await Session.StartAsync(operation, custody.Ticket.Id);

        Assert.True(custody.Ticket.IsConsumed);
        Assert.NotNull((await TicketAsync(custody.Ticket.Id)).ConsumedSeq);
        JournalAssert.Valid(Journal);
    }

    /// <summary>Authorises an operation and mints both the durable ticket row and its in-memory counterpart.</summary>
    private async Task<(OperationId Operation, TicketCustody Custody)> MintAsync(TimeSpan lifetime)
    {
        OperationId operation = await Session.ProposeAsync();
        TicketId id = await Session.AuthorizeByPolicyAsync(operation, ticketLifetime: lifetime);
        TicketRow row = await TicketAsync(id);
        var custody = new TicketCustody(AuthorityTicket.Issue(id, operation, row.Epoch, row.ActionDigest, row.IssuedUtc, row.ExpiresUtc));
        return (operation, custody);
    }

    [TicketCustodian]
    private sealed class TicketCustody(AuthorityTicket ticket)
    {
        public AuthorityTicket Ticket { get; } = ticket;
    }
}
