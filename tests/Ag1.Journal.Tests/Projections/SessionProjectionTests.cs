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

namespace Ag1.Journal.Tests.Projections;

/// <summary>The <c>session.*</c> rows of design spec §7.3.4.</summary>
public sealed class SessionProjectionTests : OpenJournalTest
{
    [Fact]
    public async Task Creating_a_session_inserts_an_active_row()
    {
        SessionRow row = await SessionRowAsync();

        Assert.Equal(SessionState.Active, row.State);
        Assert.Equal(0, row.WorkspaceMutationSeq);
        Assert.Equal(Session.Policy, row.PolicyRevision);
        Assert.Equal(Writer.Epoch, row.EpochLastActive);
        Assert.Equal(new Seq(3), row.CreatedSeq);
        Assert.Equal(new Seq(3), row.LastSeq);
    }

    [Fact]
    public async Task A_session_is_created_once_as_the_first_event_of_its_own_stream()
    {
        var policy = new PolicyRevision(Sha256Digest.Compute("p"u8));

        await RejectedAsync(ErrorCodes.EntityAlreadyExists, new SessionCreated(WorkspaceId.New(Journal.Ids), policy));
        await JournalAssert.RejectedAsync(Journal, ErrorCodes.EntityNotFound, () => Writer.AppendAsync(
            new AppendBatch(StreamId.ForSession(new SessionId(123_456)), StreamVersion.Empty, Session.Events(new SessionWorkspaceMutated())),
            Ct).AsTask());
    }

    [Fact]
    public async Task A_workspace_mutation_increments_the_counter_of_an_active_session()
    {
        AppendReceipt receipt = await Session.AppendAsync(new SessionWorkspaceMutated(), new SessionWorkspaceMutated());

        SessionRow row = await SessionRowAsync();
        Assert.Equal(2, row.WorkspaceMutationSeq);
        Assert.Equal(receipt.LastSeq, row.LastSeq);
    }

    [Fact]
    public async Task A_workspace_mutation_may_name_the_operation_that_caused_it()
    {
        OperationId operation = await Session.StartNewOperationAsync();

        await Session.AppendAsync(new OpSucceeded(operation, Sha256Digest.Compute("r"u8), EffectCertainty.Committed), new SessionWorkspaceMutated(operation));

        Assert.Equal(1, (await SessionRowAsync()).WorkspaceMutationSeq);
        await RejectedAsync(ErrorCodes.EntityNotFound, new SessionWorkspaceMutated(new OperationId(77)));
    }

    [Fact]
    public async Task A_policy_change_sets_the_revision_of_an_active_session()
    {
        var next = new PolicyRevision(Sha256Digest.Compute("policy v2"u8));

        await Session.AppendAsync(new SessionPolicyChanged(next));

        Assert.Equal(next, (await SessionRowAsync()).PolicyRevision);
    }

    [Fact]
    public async Task A_suspended_session_accepts_no_mutation_policy_change_or_proposal()
    {
        await Session.AppendAsync(new SessionSuspended(SuspendReason.Integrity));
        var policy = new PolicyRevision(Sha256Digest.Compute("policy v2"u8));

        await RejectedAsync(ErrorCodes.PreconditionViolated, new SessionWorkspaceMutated());
        await RejectedAsync(ErrorCodes.PreconditionViolated, new SessionPolicyChanged(policy));

        SessionRow row = await SessionRowAsync();
        Assert.Equal(SessionState.Suspended, row.State);
        Assert.Equal(0, row.WorkspaceMutationSeq);
        JournalAssert.Valid(Journal);
    }

    [Fact]
    public async Task Suspending_resuming_and_closing_follow_the_state_machine()
    {
        await Session.AppendAsync(new SessionSuspended(SuspendReason.Bug));
        await RejectedAsync(ErrorCodes.IllegalTransition, new SessionSuspended(SuspendReason.Bug));
        await Session.AppendAsync(new SessionResumed());
        await RejectedAsync(ErrorCodes.IllegalTransition, new SessionResumed());
        Assert.Equal(SessionState.Active, (await SessionRowAsync()).State);

        await Session.AppendAsync(new SessionClosed());

        Assert.Equal(SessionState.Closed, (await SessionRowAsync()).State);
        await RejectedAsync(ErrorCodes.IllegalTransition, new SessionClosed());
        await RejectedAsync(ErrorCodes.IllegalTransition, new SessionResumed());
        await RejectedAsync(ErrorCodes.IllegalTransition, new SessionSuspended(SuspendReason.Bug));
        JournalAssert.Valid(Journal);
    }

    [Fact]
    public async Task A_suspended_session_can_be_closed()
    {
        await Session.AppendAsync(new SessionSuspended(SuspendReason.Bug));

        await Session.AppendAsync(new SessionClosed());

        Assert.Equal(SessionState.Closed, (await SessionRowAsync()).State);
    }

    [Fact]
    public async Task Sessions_are_independent_of_each_other()
    {
        SessionScript other = await SessionScript.CreateAsync(Writer, Journal.Ids, Journal.Clock);
        await other.AppendAsync(new SessionWorkspaceMutated());
        await other.AppendAsync(new SessionSuspended(SuspendReason.Bug));

        await Session.AppendAsync(new SessionWorkspaceMutated());

        SessionRow mine = await SessionRowAsync();
        Assert.Equal((SessionState.Active, 1L), (mine.State, mine.WorkspaceMutationSeq));
        Assert.Equal(new StreamVersion(2), Session.Version);
        Assert.Equal(new StreamVersion(3), other.Version);
    }
}
