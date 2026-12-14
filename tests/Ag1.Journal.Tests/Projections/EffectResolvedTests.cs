using Ag1.Contracts.Events;
using Ag1.Domain.Errors;
using Ag1.Domain.Ids;
using Ag1.Domain.Ports;
using Ag1.Domain.Primitives;
using Ag1.Domain.StateMachines;
using Ag1.Journal.Rows;
using Ag1.Journal.Tests.Support;

namespace Ag1.Journal.Tests.Projections;

/// <summary>
/// <c>op.effect_resolved</c> (AC-1.25): accepted exactly once, only for an operation that is interrupted or
/// cancelled with an unknown effect, and only with <c>None</c> or <c>Committed</c>. The state never changes.
/// </summary>
public sealed class EffectResolvedTests : OpenJournalTest
{
    private static readonly Sha256Digest Observed = Sha256Digest.Compute("observed"u8);

    [Theory]
    [InlineData(EffectCertainty.None)]
    [InlineData(EffectCertainty.Committed)]
    public async Task An_interrupted_operation_is_resolved_once_and_stays_interrupted(EffectCertainty effect)
    {
        OperationId operation = await Session.StartNewOperationAsync();
        await Session.AppendAsync(new OpInterrupted(operation, EffectCertainty.Unknown));

        AppendReceipt receipt = await Session.AppendAsync(new OpEffectResolved(operation, effect, Observed));

        OperationRow row = await OperationAsync(operation);
        Assert.Equal(OperationState.Interrupted, row.State);
        Assert.Equal(effect, row.Effect);
        Assert.Equal(receipt.LastSeq, row.LastSeq);
        JournalAssert.Valid(Journal);
    }

    [Fact]
    public async Task A_cancelled_operation_with_an_unknown_effect_is_resolved_and_stays_cancelled()
    {
        OperationId operation = await Session.StartNewOperationAsync();
        await Session.AppendAsync(new OpCancelled(operation, EffectCertainty.Unknown));

        await Session.AppendAsync(new OpEffectResolved(operation, EffectCertainty.Committed));

        OperationRow row = await OperationAsync(operation);
        Assert.Equal((OperationState.Cancelled, EffectCertainty.Committed), (row.State, row.Effect));
    }

    [Fact]
    public async Task A_second_resolution_is_refused_whether_it_repeats_or_changes_the_value()
    {
        OperationId operation = await Session.StartNewOperationAsync();
        await Session.AppendAsync(new OpInterrupted(operation, EffectCertainty.Unknown));
        await Session.AppendAsync(new OpEffectResolved(operation, EffectCertainty.None, Observed));

        await RejectedAsync(ErrorCodes.PreconditionViolated, new OpEffectResolved(operation, EffectCertainty.None, Observed));
        await RejectedAsync(ErrorCodes.PreconditionViolated, new OpEffectResolved(operation, EffectCertainty.Committed, Observed));

        Assert.Equal(EffectCertainty.None, (await OperationAsync(operation)).Effect);
        JournalAssert.Valid(Journal);
    }

    [Fact]
    public async Task Resolving_to_unknown_is_refused()
    {
        OperationId operation = await Session.StartNewOperationAsync();
        await Session.AppendAsync(new OpInterrupted(operation, EffectCertainty.Unknown));

        await RejectedAsync(ErrorCodes.PayloadInvalid, new OpEffectResolved(operation, EffectCertainty.Unknown));

        Assert.Equal(EffectCertainty.Unknown, (await OperationAsync(operation)).Effect);
    }

    [Fact]
    public async Task Every_other_state_refuses_a_resolution_and_is_left_unchanged()
    {
        OperationId proposed = await Session.ProposeAsync();
        OperationId awaiting = await Session.ProposeAsync();
        await Session.AskAsync(awaiting);
        OperationId authorized = await Session.ProposeAsync();
        await Session.AuthorizeByPolicyAsync(authorized);
        OperationId started = await Session.StartNewOperationAsync();
        OperationId succeeded = await Session.StartNewOperationAsync();
        await Session.SucceedAsync(succeeded);
        OperationId failedUnknown = await Session.StartNewOperationAsync();
        await Session.AppendAsync(new OpFailed(failedUnknown, Observed, EffectCertainty.Unknown, "AG1-JRN-003"));
        OperationId denied = await Session.ProposeAsync();
        await Session.AppendAsync(new OpDenied(denied, "policy"));
        OperationId voided = await Session.ProposeAsync();
        await Session.AppendAsync(new OpVoided(voided, VoidReason.SessionClosed));
        OperationId cancelledClean = await Session.StartNewOperationAsync();
        await Session.AppendAsync(new OpCancelled(cancelledClean, EffectCertainty.None));
        OperationId cancelledEarly = await Session.ProposeAsync();
        await Session.AppendAsync(new OpCancelled(cancelledEarly, EffectCertainty.None));

        foreach (OperationId operation in new[] { proposed, awaiting, authorized, started, succeeded, failedUnknown, denied, voided, cancelledClean, cancelledEarly })
        {
            OperationRow before = await OperationAsync(operation);

            await RejectedAsync(ErrorCodes.PreconditionViolated, new OpEffectResolved(operation, EffectCertainty.None));

            Assert.Equal(before, await OperationAsync(operation));
        }

        await RejectedAsync(ErrorCodes.EntityNotFound, new OpEffectResolved(new OperationId(404), EffectCertainty.None));
        JournalAssert.Valid(Journal);
    }

    [Fact]
    public async Task An_operation_interrupted_by_recovery_can_be_resolved_in_the_next_epoch()
    {
        OperationId operation = await Session.StartNewOperationAsync();

        await ReopenAsync();
        OperationRow interrupted = await OperationAsync(operation);
        await Session.AppendAsync(new OpEffectResolved(operation, EffectCertainty.Committed, Observed));

        Assert.Equal((OperationState.Interrupted, EffectCertainty.Unknown), (interrupted.State, interrupted.Effect));
        Assert.Equal((OperationState.Interrupted, EffectCertainty.Committed), ((await OperationAsync(operation)).State, (await OperationAsync(operation)).Effect));
        JournalAssert.Valid(Journal);
    }
}
