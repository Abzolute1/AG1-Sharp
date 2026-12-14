using Ag1.Contracts.Events;
using Ag1.Domain.Errors;
using Ag1.Domain.Ids;
using Ag1.Domain.Ports;
using Ag1.Domain.Primitives;
using Ag1.Domain.StateMachines;
using Ag1.Journal.Rows;
using Ag1.Journal.Tests.Support;
using Ag1.Testing.Journals;

namespace Ag1.Journal.Tests.Projections;

/// <summary>
/// The <c>op.*</c> rows of design spec §7.3.4: one positive test per rule and, for each precondition, a
/// negative test that leaves the journal unchanged (AC-1.11).
/// </summary>
public sealed class OperationProjectionTests : OpenJournalTest
{
    private static readonly Sha256Digest Action = SessionScript.DefaultAction;
    private static readonly Sha256Digest Receipt = Sha256Digest.Compute("receipt"u8);

    [Fact]
    public async Task Proposing_inserts_a_proposed_operation()
    {
        OperationId operation = OperationId.New(Journal.Ids);
        var key = Sha256Digest.Compute("key"u8);

        AppendReceipt receipt = await Session.AppendAsync(new OpProposed(operation, "tool", key, Action));

        OperationRow row = await OperationAsync(operation);
        Assert.Equal(
            new OperationRow(operation, Session.SessionId, "tool", key, OperationState.Proposed, EffectCertainty.None, Action, null, Writer.Epoch, null, receipt.FirstSeq, receipt.FirstSeq),
            row);
        JournalAssert.Valid(Journal);
    }

    [Fact]
    public async Task Proposing_requires_an_active_session_a_fresh_id_and_a_well_formed_kind()
    {
        OperationId existing = await Session.ProposeAsync();
        var key = Sha256Digest.Compute("another key"u8);

        await RejectedAsync(ErrorCodes.EntityAlreadyExists, new OpProposed(existing, "tool", key, Action));
        await RejectedAsync(ErrorCodes.PayloadInvalid, new OpProposed(OperationId.New(Journal.Ids), "Tool!", key, Action));
        await RejectedAsync(ErrorCodes.PayloadInvalid, new OpProposed(OperationId.New(Journal.Ids), string.Empty, key, Action));

        await Session.AppendAsync(new SessionSuspended(SuspendReason.Bug));
        await RejectedAsync(ErrorCodes.PreconditionViolated, new OpProposed(OperationId.New(Journal.Ids), "tool", key, Action));
        JournalAssert.Valid(Journal);
    }

    [Fact]
    public async Task Policy_authorises_a_proposed_operation()
    {
        OperationId operation = await Session.ProposeAsync();

        AppendReceipt receipt = await Session.AppendAsync(new OpAuthorized(operation, AuthorizationBasis.Policy));

        OperationRow row = await OperationAsync(operation);
        Assert.Equal(OperationState.Authorized, row.State);
        Assert.Equal(receipt.LastSeq, row.LastSeq);
    }

    [Fact]
    public async Task Policy_cannot_authorise_what_is_not_proposed_or_borrow_an_approval()
    {
        OperationId awaiting = await Session.ProposeAsync();
        ApprovalId approval = await Session.AskAsync(awaiting);
        OperationId proposed = await Session.ProposeAsync();

        await RejectedAsync(ErrorCodes.IllegalTransition, new OpAuthorized(awaiting, AuthorizationBasis.Policy));
        await RejectedAsync(ErrorCodes.IllegalTransition, new OpAuthorized(proposed, AuthorizationBasis.Policy, approval));
        await RejectedAsync(ErrorCodes.EntityNotFound, new OpAuthorized(new OperationId(424_242), AuthorizationBasis.Policy));
        JournalAssert.Valid(Journal);
    }

    [Fact]
    public async Task An_approval_authorises_only_with_its_consumption_in_the_same_batch()
    {
        OperationId operation = await Session.ProposeAsync();
        ApprovalId approval = await Session.AskAsync(operation);
        await Session.AppendAsync(new ApprovalGranted(approval));

        await RejectedAsync(ErrorCodes.PreconditionViolated, new OpAuthorized(operation, AuthorizationBasis.Approval, approval));
        await RejectedAsync(ErrorCodes.IllegalTransition, new OpAuthorized(operation, AuthorizationBasis.Approval));
        await RejectedAsync(
            ErrorCodes.PreconditionViolated,
            new ApprovalConsumed(approval, operation, Action),
            new OpAuthorized(operation, AuthorizationBasis.Approval, new ApprovalId(777)));

        await Session.AppendAsync(
            new ApprovalConsumed(approval, operation, Action),
            new OpAuthorized(operation, AuthorizationBasis.Approval, approval));

        Assert.Equal(OperationState.Authorized, (await OperationAsync(operation)).State);
        Assert.Equal(ApprovalState.Consumed, (await ApprovalAsync(approval)).State);
        JournalAssert.Valid(Journal);
    }

    [Fact]
    public async Task Authorisation_by_approval_requires_an_operation_awaiting_approval()
    {
        OperationId proposed = await Session.ProposeAsync();

        await RejectedAsync(ErrorCodes.IllegalTransition, new OpAuthorized(proposed, AuthorizationBasis.Approval, new ApprovalId(1)));
    }

    [Fact]
    public async Task Starting_consumes_the_ticket_and_marks_the_effect_unknown()
    {
        OperationId operation = await Session.ProposeAsync();
        TicketId ticket = await Session.AuthorizeByPolicyAsync(operation);
        var before = Sha256Digest.Compute("before"u8);
        var intended = Sha256Digest.Compute("intended"u8);

        AppendReceipt receipt = await Session.AppendAsync(
            new TicketConsumed(ticket, operation, Action),
            new OpStarted(operation, ticket, before, intended));

        OperationRow row = await OperationAsync(operation);
        Assert.Equal(OperationState.Started, row.State);
        Assert.Equal(EffectCertainty.Unknown, row.Effect);
        Assert.Equal(Writer.Epoch, row.EpochStarted);
        Assert.Equal(receipt.FirstSeq, (await TicketAsync(ticket)).ConsumedSeq);
        JournalAssert.Valid(Journal);
    }

    [Fact]
    public async Task Starting_requires_an_authorised_operation_and_its_own_ticket_consumed_in_the_same_batch()
    {
        OperationId operation = await Session.ProposeAsync();
        TicketId ticket = await Session.AuthorizeByPolicyAsync(operation);
        OperationId other = await Session.ProposeAsync();
        TicketId otherTicket = await Session.AuthorizeByPolicyAsync(other);
        OperationId proposed = await Session.ProposeAsync();

        await RejectedAsync(ErrorCodes.PreconditionViolated, new OpStarted(operation, ticket));
        await RejectedAsync(ErrorCodes.PreconditionViolated, new TicketConsumed(otherTicket, other, Action), new OpStarted(operation, otherTicket));
        await RejectedAsync(ErrorCodes.PreconditionViolated, new OpStarted(operation, ticket), new TicketConsumed(ticket, operation, Action));
        await RejectedAsync(ErrorCodes.IllegalTransition, new OpStarted(proposed, ticket));
        await RejectedAsync(
            ErrorCodes.PayloadInvalid,
            new TicketConsumed(ticket, operation, Action),
            new OpStarted(operation, ticket, TargetBefore: Receipt));

        Assert.Null((await TicketAsync(ticket)).ConsumedSeq);
        Assert.Equal(OperationState.Authorized, (await OperationAsync(operation)).State);
        JournalAssert.Valid(Journal);
    }

    [Fact]
    public async Task Succeeding_and_failing_settle_a_started_operation_with_the_receipts_effect()
    {
        OperationId succeeded = await Session.StartNewOperationAsync();
        OperationId failed = await Session.StartNewOperationAsync();

        await Session.AppendAsync(new OpSucceeded(succeeded, Receipt, EffectCertainty.Committed));
        await Session.AppendAsync(new OpFailed(failed, Receipt, EffectCertainty.Unknown, "AG1-JRN-003"));

        OperationRow first = await OperationAsync(succeeded);
        OperationRow second = await OperationAsync(failed);
        Assert.Equal((OperationState.Succeeded, EffectCertainty.Committed, (Sha256Digest?)Receipt), (first.State, first.Effect, first.ResultDigest));
        Assert.Equal((OperationState.Failed, EffectCertainty.Unknown, (Sha256Digest?)Receipt), (second.State, second.Effect, second.ResultDigest));
        JournalAssert.Valid(Journal);
    }

    [Fact]
    public async Task Settling_requires_a_started_operation_and_a_well_formed_receipt()
    {
        OperationId authorized = await Session.ProposeAsync();
        await Session.AuthorizeByPolicyAsync(authorized);
        OperationId started = await Session.StartNewOperationAsync();

        await RejectedAsync(ErrorCodes.IllegalTransition, new OpSucceeded(authorized, Receipt, EffectCertainty.None));
        await RejectedAsync(ErrorCodes.IllegalTransition, new OpFailed(authorized, Receipt, EffectCertainty.None, "AG1-JRN-003"));
        await RejectedAsync(ErrorCodes.PayloadInvalid, new OpSucceeded(started, Receipt, EffectCertainty.Unknown));
        await RejectedAsync(ErrorCodes.PayloadInvalid, new OpFailed(started, Receipt, EffectCertainty.None, "not a code"));
        await RejectedAsync(ErrorCodes.EntityNotFound, new OpSucceeded(new OperationId(9), Receipt, EffectCertainty.None));

        Assert.Equal(OperationState.Started, (await OperationAsync(started)).State);
        JournalAssert.Valid(Journal);
    }

    [Fact]
    public async Task The_remaining_triggers_follow_the_state_machine()
    {
        OperationId denied = await Session.ProposeAsync();
        OperationId expired = await Session.ProposeAsync();
        OperationId voided = await Session.ProposeAsync();
        OperationId cancelledEarly = await Session.ProposeAsync();
        OperationId cancelledLate = await Session.StartNewOperationAsync();
        OperationId interrupted = await Session.StartNewOperationAsync();
        await Session.AskAsync(expired);

        await Session.AppendAsync(new OpDenied(denied, "policy.deny_rule"));
        await Session.AppendAsync(new OpExpired(expired));
        await Session.AppendAsync(new OpVoided(voided, VoidReason.SessionClosed));
        await Session.AppendAsync(new OpCancelled(cancelledEarly, EffectCertainty.None));
        await Session.AppendAsync(new OpCancelled(cancelledLate, EffectCertainty.Unknown));
        await Session.AppendAsync(new OpInterrupted(interrupted, EffectCertainty.Unknown));

        Assert.Equal(OperationState.Denied, (await OperationAsync(denied)).State);
        Assert.Equal(OperationState.Expired, (await OperationAsync(expired)).State);
        Assert.Equal(OperationState.Voided, (await OperationAsync(voided)).State);
        Assert.Equal((OperationState.Cancelled, EffectCertainty.None), ((await OperationAsync(cancelledEarly)).State, (await OperationAsync(cancelledEarly)).Effect));
        Assert.Equal((OperationState.Cancelled, EffectCertainty.Unknown), ((await OperationAsync(cancelledLate)).State, (await OperationAsync(cancelledLate)).Effect));
        Assert.Equal((OperationState.Interrupted, EffectCertainty.Unknown), ((await OperationAsync(interrupted)).State, (await OperationAsync(interrupted)).Effect));
        JournalAssert.Valid(Journal);
    }

    [Fact]
    public async Task Illegal_triggers_and_impossible_effects_are_refused()
    {
        OperationId proposed = await Session.ProposeAsync();
        OperationId started = await Session.StartNewOperationAsync();
        OperationId done = await Session.StartNewOperationAsync();
        await Session.SucceedAsync(done);

        await RejectedAsync(ErrorCodes.IllegalTransition, new OpExpired(proposed));
        await RejectedAsync(ErrorCodes.IllegalTransition, new OpInterrupted(proposed, EffectCertainty.Unknown));
        await RejectedAsync(ErrorCodes.IllegalTransition, new OpApprovalRequired(started));
        await RejectedAsync(ErrorCodes.IllegalTransition, new OpVoided(started, VoidReason.EpochFenced));
        await RejectedAsync(ErrorCodes.IllegalTransition, new OpDenied(started, "late"));
        await RejectedAsync(ErrorCodes.PayloadInvalid, new OpDenied(proposed, "line\nbreak"));
        await RejectedAsync(ErrorCodes.PayloadInvalid, new OpCancelled(proposed, EffectCertainty.Unknown));
        await RejectedAsync(ErrorCodes.PayloadInvalid, new OpCancelled(started, EffectCertainty.Committed));
        await RejectedAsync(ErrorCodes.PayloadInvalid, new OpInterrupted(started, EffectCertainty.None));
        foreach (EventPayload afterTerminal in new EventPayload[]
                 {
                     new OpAuthorized(done, AuthorizationBasis.Policy), new OpApprovalRequired(done), new OpDenied(done, "x"),
                     new OpExpired(done), new OpVoided(done, VoidReason.EpochFenced), new OpCancelled(done, EffectCertainty.None),
                     new OpInterrupted(done, EffectCertainty.Unknown),
                 })
        {
            await RejectedAsync(ErrorCodes.IllegalTransition, afterTerminal);
        }

        JournalAssert.Valid(Journal);
    }

    [Fact]
    public async Task An_operation_cannot_be_driven_from_another_sessions_stream()
    {
        OperationId operation = await Session.ProposeAsync();
        SessionScript other = await SessionScript.CreateAsync(Writer, Journal.Ids, Journal.Clock);

        await JournalAssert.RejectedAsync(Journal, ErrorCodes.PreconditionViolated, () => other.AppendAsync(new OpDenied(operation, "x")));
        await JournalAssert.RejectedAsync(Journal, ErrorCodes.PreconditionViolated, () => other.AppendAsync(new SessionWorkspaceMutated(operation)));
    }
}
