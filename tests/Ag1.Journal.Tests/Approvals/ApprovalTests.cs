using Ag1.Contracts.Events;
using Ag1.Domain.Authority;
using Ag1.Domain.Errors;
using Ag1.Domain.Ids;
using Ag1.Domain.Ports;
using Ag1.Domain.Primitives;
using Ag1.Domain.StateMachines;
using Ag1.Journal.Rows;
using Ag1.Journal.Tests.Support;
using Ag1.Testing.Journals;

namespace Ag1.Journal.Tests.Approvals;

/// <summary>
/// The <c>approval.*</c> rows of design spec §7.3.4 and the invariant they implement (SI-08): an approval
/// authorises exactly one operation, once, before its expiry, in its own epoch, at the workspace mutation
/// sequence and policy revision at which it was requested. These are the authority-containment probes of P1.
/// </summary>
public sealed class ApprovalTests : OpenJournalTest
{
    private static readonly Sha256Digest Action = SessionScript.DefaultAction;
    private static readonly Sha256Digest OtherAction = Sha256Digest.Compute("another action"u8);

    [Fact]
    public async Task Requesting_records_what_the_approval_is_bound_to()
    {
        OperationId operation = await Session.ProposeAsync();
        await Session.AppendAsync(new SessionWorkspaceMutated());

        ApprovalId approval = await Session.AskAsync(operation);

        ApprovalRow row = await ApprovalAsync(approval);
        Assert.Equal(ApprovalState.Requested, row.State);
        Assert.Equal(operation, row.OperationId);
        Assert.Equal(Action, row.ActionDigest);
        Assert.Equal(1, row.WorkspaceMutationSeq);
        Assert.Equal(Session.Policy, row.PolicyRevision);
        Assert.Equal(Journal.Clock.GetUtcNow(), row.RequestedUtc);
        Assert.Equal(Journal.Clock.GetUtcNow().AddSeconds(600), row.RequestExpiresUtc);
        Assert.Equal(Writer.Epoch, row.Epoch);
        Assert.Null(row.GrantedUtc);
        Assert.Equal(OperationState.AwaitingApproval, (await OperationAsync(operation)).State);
    }

    [Fact]
    public async Task An_approval_asked_for_under_an_older_policy_is_neither_granted_nor_consumed()
    {
        // Design spec §7.6, SI-08; revision 19 (S-P3-24): the cut is the policy event's commit, read in the
        // append's own transaction, whatever the session's own revision still says.
        OperationId operation = await Session.ProposeAsync();
        ApprovalId waiting = await Session.AskAsync(operation);
        OperationId other = await Session.ProposeAsync();
        ApprovalId granted = await Session.AskAsync(other);
        await Session.AppendAsync(new ApprovalGranted(granted));
        Ag1.Domain.Policy.PolicyDocument changed = Ag1.Domain.Policy.PolicyDocument.Default.WithMode(Ag1.Domain.Policy.SessionMode.Autonomous);
        await Writer.AppendAsync(
            new AppendBatch(StreamId.Policy, StreamVersion.Empty, [EventRegistry.CreateEvent(EventId.New(Journal.Ids), new PolicyModeChanged(Ag1.Domain.Policy.SessionMode.Autonomous, changed.Revision))]),
            Ct);

        await RejectedAsync(ErrorCodes.ApprovalStale, new ApprovalGranted(waiting));
        await RejectedAsync(ErrorCodes.ApprovalStale, new ApprovalConsumed(granted, other, Action));
        Assert.Equal(ApprovalState.Requested, (await ApprovalAsync(waiting)).State);
        Assert.Equal(ApprovalState.Granted, (await ApprovalAsync(granted)).State);
    }

    [Fact]
    public async Task A_request_must_match_its_operation_and_the_sessions_current_state()
    {
        OperationId proposed = await Session.ProposeAsync();
        OperationId awaiting = await Session.ProposeAsync();
        await Session.AppendAsync(new OpApprovalRequired(awaiting));
        ApprovalId id = ApprovalId.New(Journal.Ids);
        var otherPolicy = new PolicyRevision(Sha256Digest.Compute("policy v2"u8));

        await RejectedAsync(ErrorCodes.PreconditionViolated, new ApprovalRequested(id, proposed, Action, 0, Session.Policy));
        await RejectedAsync(ErrorCodes.ApprovalDigestMismatch, new ApprovalRequested(id, awaiting, OtherAction, 0, Session.Policy));
        await RejectedAsync(ErrorCodes.ApprovalStale, new ApprovalRequested(id, awaiting, Action, 1, Session.Policy));
        await RejectedAsync(ErrorCodes.ApprovalStale, new ApprovalRequested(id, awaiting, Action, 0, otherPolicy));
        await RejectedAsync(ErrorCodes.EntityNotFound, new ApprovalRequested(id, new OperationId(5), Action, 0, Session.Policy));

        await Session.AppendAsync(new ApprovalRequested(id, awaiting, Action, 0, Session.Policy));
        await RejectedAsync(ErrorCodes.EntityAlreadyExists, new ApprovalRequested(id, awaiting, Action, 0, Session.Policy));
        JournalAssert.Valid(Journal);
    }

    [Fact]
    public async Task Granting_starts_the_thirty_second_window()
    {
        OperationId operation = await Session.ProposeAsync();
        ApprovalId approval = await Session.AskAsync(operation);
        Journal.Clock.Advance(TimeSpan.FromSeconds(599));

        await Session.AppendAsync(new ApprovalGranted(approval));

        ApprovalRow row = await ApprovalAsync(approval);
        Assert.Equal(ApprovalState.Granted, row.State);
        Assert.Equal(Journal.Clock.GetUtcNow(), row.GrantedUtc);
        Assert.Equal(Journal.Clock.GetUtcNow().AddSeconds(30), row.GrantExpiresUtc);
    }

    [Fact]
    public async Task An_answer_after_the_request_expired_is_refused()
    {
        OperationId operation = await Session.ProposeAsync();
        ApprovalId approval = await Session.AskAsync(operation);
        Journal.Clock.Advance(TimeSpan.FromSeconds(600));

        Ag1Exception error = await RejectedAsync(ErrorCodes.ApprovalExpired, new ApprovalGranted(approval));

        Assert.Equal(ErrorClass.Policy, error.Class);
        Assert.Equal(ApprovalState.Requested, (await ApprovalAsync(approval)).State);
    }

    [Fact]
    public async Task An_approval_cannot_be_granted_twice_or_after_it_ended()
    {
        OperationId operation = await Session.ProposeAsync();
        ApprovalId granted = await Session.AskAsync(operation);
        await Session.AppendAsync(new ApprovalGranted(granted));
        OperationId second = await Session.ProposeAsync();
        ApprovalId denied = await Session.AskAsync(second);
        await Session.AppendAsync(new ApprovalDenied(denied), new OpDenied(second, "user.denied"));

        await RejectedAsync(ErrorCodes.IllegalTransition, new ApprovalGranted(granted));
        await RejectedAsync(ErrorCodes.IllegalTransition, new ApprovalGranted(denied));
        await RejectedAsync(ErrorCodes.EntityNotFound, new ApprovalGranted(new ApprovalId(31_337)));
        JournalAssert.Valid(Journal);
    }

    [Fact]
    public async Task A_granted_approval_authorises_its_operation_once()
    {
        OperationId operation = await Session.ProposeAsync();
        ApprovalId approval = await Session.AskAsync(operation);
        await Session.AppendAsync(new ApprovalGranted(approval));
        Journal.Clock.Advance(TimeSpan.FromSeconds(29));

        TicketId ticket = await Session.ConsumeApprovalAsync(approval, operation);

        Assert.Equal(ApprovalState.Consumed, (await ApprovalAsync(approval)).State);
        Assert.Equal(OperationState.Authorized, (await OperationAsync(operation)).State);
        Assert.Null((await TicketAsync(ticket)).ConsumedSeq);
        JournalAssert.Valid(Journal);
    }

    [Fact]
    public async Task Replay_a_consumed_approval_cannot_be_consumed_again()
    {
        OperationId operation = await Session.ProposeAsync();
        ApprovalId approval = await Session.AskAsync(operation);
        await Session.AppendAsync(new ApprovalGranted(approval));
        await Session.ConsumeApprovalAsync(approval, operation);

        Ag1Exception error = await RejectedAsync(
            ErrorCodes.ApprovalAlreadyConsumed,
            new ApprovalConsumed(approval, operation, Action),
            new OpAuthorized(operation, AuthorizationBasis.Approval, approval));

        Assert.IsType<AuthorityException>(error);
        JournalAssert.Valid(Journal);
    }

    [Fact]
    public async Task Approve_then_mutate_a_workspace_change_after_the_request_voids_the_approval()
    {
        OperationId operation = await Session.ProposeAsync();
        ApprovalId approval = await Session.AskAsync(operation);
        await Session.AppendAsync(new ApprovalGranted(approval));

        await Session.AppendAsync(new SessionWorkspaceMutated());

        await RejectedAsync(
            ErrorCodes.ApprovalStale,
            new ApprovalConsumed(approval, operation, Action),
            new OpAuthorized(operation, AuthorizationBasis.Approval, approval));
        Assert.Equal(ApprovalState.Granted, (await ApprovalAsync(approval)).State);
        Assert.Equal(OperationState.AwaitingApproval, (await OperationAsync(operation)).State);
        JournalAssert.Valid(Journal);
    }

    [Fact]
    public async Task Approve_then_change_policy_a_policy_change_after_the_request_voids_the_approval()
    {
        OperationId operation = await Session.ProposeAsync();
        ApprovalId approval = await Session.AskAsync(operation);
        await Session.AppendAsync(new ApprovalGranted(approval));
        PolicyRevision original = Session.Policy;

        await Session.AppendAsync(new SessionPolicyChanged(new PolicyRevision(Sha256Digest.Compute("policy v2"u8))));

        await RejectedAsync(
            ErrorCodes.ApprovalStale,
            new ApprovalConsumed(approval, operation, Action),
            new OpAuthorized(operation, AuthorizationBasis.Approval, approval));

        // Restoring the old policy does not help while the workspace has not changed back - but here it does match
        // again, which is exactly the binding: the approval is tied to a state, not to a moment.
        await Session.AppendAsync(new SessionPolicyChanged(original));
        await Session.ConsumeApprovalAsync(approval, operation);
        JournalAssert.Valid(Journal);
    }

    [Fact]
    public async Task A_mutation_between_request_and_grant_also_blocks_consumption()
    {
        OperationId operation = await Session.ProposeAsync();
        ApprovalId approval = await Session.AskAsync(operation);
        await Session.AppendAsync(new SessionWorkspaceMutated());
        await Session.AppendAsync(new ApprovalGranted(approval));

        await RejectedAsync(
            ErrorCodes.ApprovalStale,
            new ApprovalConsumed(approval, operation, Action),
            new OpAuthorized(operation, AuthorizationBasis.Approval, approval));
    }

    [Fact]
    public async Task Consumption_requires_a_live_grant_for_this_action_and_operation()
    {
        OperationId operation = await Session.ProposeAsync();
        ApprovalId approval = await Session.AskAsync(operation);
        OperationId other = await Session.ProposeAsync();
        await Session.AskAsync(other);
        EventPayload authorize = new OpAuthorized(operation, AuthorizationBasis.Approval, approval);

        await RejectedAsync(ErrorCodes.IllegalTransition, new ApprovalConsumed(approval, operation, Action), authorize);

        await Session.AppendAsync(new ApprovalGranted(approval));
        await RejectedAsync(ErrorCodes.ApprovalDigestMismatch, new ApprovalConsumed(approval, operation, OtherAction), authorize);
        await RejectedAsync(ErrorCodes.PreconditionViolated, new ApprovalConsumed(approval, other, Action), authorize);
        await RejectedAsync(ErrorCodes.PreconditionViolated, new ApprovalConsumed(approval, operation, Action));
        await RejectedAsync(ErrorCodes.EntityNotFound, new ApprovalConsumed(new ApprovalId(8), operation, Action), authorize);

        Journal.Clock.Advance(TimeSpan.FromSeconds(30));
        await RejectedAsync(ErrorCodes.ApprovalExpired, new ApprovalConsumed(approval, operation, Action), authorize);
        Assert.Equal(ApprovalState.Granted, (await ApprovalAsync(approval)).State);
        JournalAssert.Valid(Journal);
    }

    [Fact]
    public async Task An_approval_from_an_earlier_epoch_can_never_be_granted_or_consumed()
    {
        OperationId requestedOperation = await Session.ProposeAsync();
        ApprovalId requested = await Session.AskAsync(requestedOperation);
        OperationId grantedOperation = await Session.ProposeAsync();
        ApprovalId granted = await Session.AskAsync(grantedOperation);
        await Session.AppendAsync(new ApprovalGranted(granted));

        await ReopenAsync();
        await Session.AppendAsync(new SessionResumed());

        Ag1Exception grantError = await RejectedAsync(ErrorCodes.ApprovalFenced, new ApprovalGranted(requested));
        Ag1Exception consumeError = await RejectedAsync(
            ErrorCodes.ApprovalFenced,
            new ApprovalConsumed(granted, grantedOperation, Action),
            new OpAuthorized(grantedOperation, AuthorizationBasis.Approval, granted));

        Assert.Equal(ErrorClass.Fenced, grantError.Class);
        Assert.Equal(ErrorClass.Fenced, consumeError.Class);
        Assert.Equal(ApprovalState.Voided, (await ApprovalAsync(requested)).State);
        Assert.Equal(ApprovalState.Voided, (await ApprovalAsync(granted)).State);
        JournalAssert.Valid(Journal);
    }

    [Fact]
    public async Task Denying_expiring_and_voiding_follow_the_state_machine()
    {
        ApprovalId denied = await Session.AskAsync(await Session.ProposeAsync());
        ApprovalId expiredRequest = await Session.AskAsync(await Session.ProposeAsync());
        ApprovalId voidedRequest = await Session.AskAsync(await Session.ProposeAsync());
        ApprovalId expiredGrant = await Session.AskAsync(await Session.ProposeAsync());
        ApprovalId voidedGrant = await Session.AskAsync(await Session.ProposeAsync());
        await Session.AppendAsync(new ApprovalGranted(expiredGrant), new ApprovalGranted(voidedGrant));

        await Session.AppendAsync(
            new ApprovalDenied(denied),
            new ApprovalExpired(expiredRequest),
            new ApprovalVoided(voidedRequest, VoidReason.OperationCancelled),
            new ApprovalExpired(expiredGrant),
            new ApprovalVoided(voidedGrant, VoidReason.WorkspaceMutated));

        Assert.Equal(ApprovalState.Denied, (await ApprovalAsync(denied)).State);
        Assert.Equal(ApprovalState.Expired, (await ApprovalAsync(expiredRequest)).State);
        Assert.Equal(ApprovalState.Voided, (await ApprovalAsync(voidedRequest)).State);
        Assert.Equal(ApprovalState.Expired, (await ApprovalAsync(expiredGrant)).State);
        Assert.Equal(ApprovalState.Voided, (await ApprovalAsync(voidedGrant)).State);

        await RejectedAsync(ErrorCodes.IllegalTransition, new ApprovalDenied(voidedGrant));
        await RejectedAsync(ErrorCodes.IllegalTransition, new ApprovalExpired(denied));
        await RejectedAsync(ErrorCodes.IllegalTransition, new ApprovalVoided(expiredRequest, VoidReason.EpochFenced));
        JournalAssert.Valid(Journal);
    }

    [Fact]
    public async Task A_granted_approval_cannot_be_denied()
    {
        ApprovalId approval = await Session.AskAsync(await Session.ProposeAsync());
        await Session.AppendAsync(new ApprovalGranted(approval));

        await RejectedAsync(ErrorCodes.IllegalTransition, new ApprovalDenied(approval));
    }

    [Fact]
    public async Task The_durable_guard_matches_the_in_memory_grant()
    {
        OperationId operation = await Session.ProposeAsync();
        ApprovalId approval = await Session.AskAsync(operation);
        AppendReceipt receipt = await Session.AppendAsync(new ApprovalGranted(approval));
        ApprovalRow row = await ApprovalAsync(approval);
        var custody = new GrantCustody(ApprovalGrant.Grant(
            approval,
            operation,
            row.Epoch,
            new ApprovalBinding(row.ActionDigest, row.WorkspaceMutationSeq, row.PolicyRevision),
            row.GrantedUtc!.Value,
            row.GrantExpiresUtc!.Value));

        custody.Grant.Consume(Writer.Epoch, new ApprovalBinding(Action, Session.WorkspaceMutationSeq, Session.Policy), Journal.Clock.GetUtcNow());
        await Session.ConsumeApprovalAsync(approval, operation);

        Assert.True(custody.Grant.IsConsumed);
        Assert.Equal(ApprovalState.Consumed, (await ApprovalAsync(approval)).State);
        Assert.Equal(OperationState.Authorized, (await OperationAsync(operation)).State);
        Assert.Equal(receipt.LastSeq.Value + 1, (await ApprovalAsync(approval)).LastSeq.Value);
    }

    [TicketCustodian]
    private sealed class GrantCustody(ApprovalGrant grant)
    {
        public ApprovalGrant Grant { get; } = grant;
    }
}
