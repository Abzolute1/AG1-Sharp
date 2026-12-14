using Ag1.Contracts.Events;
using Ag1.Domain.Errors;
using Ag1.Domain.Ids;
using Ag1.Domain.Ports;
using Ag1.Domain.Primitives;
using Ag1.Domain.StateMachines;
using Ag1.Journal.Rows;
using Ag1.Journal.Tests.Support;
using Ag1.Testing.Journals;

namespace Ag1.Journal.Tests.Journal;

/// <summary>
/// Receipts are idempotent (design spec §7.2 rule 3, AC-1.12): re-proposing with the same key and digest
/// returns the original; the same key with a different digest is an integrity error; settling twice with the
/// same result is a no-op.
/// </summary>
public sealed class IdempotencyTests : OpenJournalTest
{
    private static readonly Sha256Digest Key = Sha256Digest.Compute("idempotency key"u8);
    private static readonly Sha256Digest Action = SessionScript.DefaultAction;
    private static readonly Sha256Digest Receipt = Sha256Digest.Compute("receipt"u8);

    [Fact]
    public async Task Re_proposing_with_the_same_key_and_digest_returns_the_original()
    {
        OperationId original = OperationId.New(Journal.Ids);
        AppendReceipt first = await Session.AppendAsync(new OpProposed(original, "tool", Key, Action));
        JournalHead before = await JournalAssert.HeadAsync(Journal);

        AppendReceipt again = await Session.AppendAsync(new OpProposed(OperationId.New(Journal.Ids), "tool", Key, Action));

        Assert.True(again.WasReplay);
        Assert.False(first.WasReplay);
        Assert.Equal(first.FirstSeq, again.FirstSeq);
        Assert.Equal(first.LastSeq, again.LastSeq);
        Assert.Equal(first.NewVersion, again.NewVersion);
        Assert.Equal(before, await JournalAssert.HeadAsync(Journal));
        await using JournalReader reader = Journal.OpenReader();
        JournalEvent stored = (await reader.ReadAsync(again.FirstSeq, 1, Ct))[0];
        Assert.Equal(original, ((OpProposed)EventRegistry.Decode(stored.Type, stored.SchemaVersion, stored.Payload.Span)).OperationId);
        JournalAssert.Valid(Journal);
    }

    [Fact]
    public async Task The_original_is_returned_even_after_the_operation_has_moved_on()
    {
        OperationId original = OperationId.New(Journal.Ids);
        AppendReceipt first = await Session.AppendAsync(new OpProposed(original, "tool", Key, Action));
        TicketId ticket = await Session.AuthorizeByPolicyAsync(original);
        await Session.StartAsync(original, ticket);
        await Session.SucceedAsync(original);

        AppendReceipt again = await Session.AppendAsync(new OpProposed(OperationId.New(Journal.Ids), "tool", Key, Action));

        Assert.True(again.WasReplay);
        Assert.Equal(first.FirstSeq, again.FirstSeq);
        Assert.Equal(OperationState.Succeeded, (await OperationAsync(original)).State);
    }

    [Fact]
    public async Task The_same_key_with_a_different_digest_is_an_integrity_error()
    {
        await Session.AppendAsync(new OpProposed(OperationId.New(Journal.Ids), "tool", Key, Action));

        Ag1Exception error = await RejectedAsync(
            ErrorCodes.IdempotencyMismatch,
            new OpProposed(OperationId.New(Journal.Ids), "tool", Key, Sha256Digest.Compute("different action"u8)));

        Assert.Equal(ErrorClass.Integrity, error.Class);
        JournalAssert.Valid(Journal);
    }

    [Fact]
    public async Task A_key_is_unique_across_sessions()
    {
        await Session.AppendAsync(new OpProposed(OperationId.New(Journal.Ids), "tool", Key, Action));
        SessionScript other = await SessionScript.CreateAsync(Writer, Journal.Ids, Journal.Clock);

        AppendReceipt replay = await other.AppendAsync(new OpProposed(OperationId.New(Journal.Ids), "tool", Key, Action));

        Assert.True(replay.WasReplay);
        Assert.Equal(new StreamVersion(1), other.Version);
    }

    [Fact]
    public async Task Settling_twice_with_the_same_result_is_a_no_op()
    {
        OperationId operation = await Session.StartNewOperationAsync();
        AppendReceipt first = await Session.AppendAsync(new OpSucceeded(operation, Receipt, EffectCertainty.Committed));
        JournalHead before = await JournalAssert.HeadAsync(Journal);
        OperationRow row = await OperationAsync(operation);

        AppendReceipt again = await Session.AppendAsync(new OpSucceeded(operation, Receipt, EffectCertainty.Committed));

        Assert.True(again.WasReplay);
        Assert.Equal(first.LastSeq, again.LastSeq);
        Assert.Equal(before, await JournalAssert.HeadAsync(Journal));
        Assert.Equal(row, await OperationAsync(operation));
    }

    [Fact]
    public async Task A_repeated_settlement_batch_does_not_repeat_its_workspace_mutation()
    {
        OperationId operation = await Session.StartNewOperationAsync();
        await Session.AppendAsync(new OpSucceeded(operation, Receipt, EffectCertainty.Committed), new SessionWorkspaceMutated(operation));

        AppendReceipt again = await Session.AppendAsync(new OpSucceeded(operation, Receipt, EffectCertainty.Committed), new SessionWorkspaceMutated(operation));

        Assert.True(again.WasReplay);
        Assert.Equal(1, (await SessionRowAsync()).WorkspaceMutationSeq);
        Assert.Equal(1, Session.WorkspaceMutationSeq);
        JournalAssert.Valid(Journal);
    }

    [Fact]
    public async Task Settling_twice_with_a_different_result_is_an_integrity_error()
    {
        OperationId succeeded = await Session.StartNewOperationAsync();
        await Session.AppendAsync(new OpSucceeded(succeeded, Receipt, EffectCertainty.Committed));
        OperationId failed = await Session.StartNewOperationAsync();
        await Session.AppendAsync(new OpFailed(failed, Receipt, EffectCertainty.None, "AG1-JRN-003"));
        var other = Sha256Digest.Compute("other receipt"u8);

        Ag1Exception first = await RejectedAsync(ErrorCodes.ResultMismatch, new OpSucceeded(succeeded, other, EffectCertainty.Committed));
        await RejectedAsync(ErrorCodes.ResultMismatch, new OpFailed(failed, other, EffectCertainty.None, "AG1-JRN-003"));

        Assert.Equal(ErrorClass.Integrity, first.Class);
        JournalAssert.Valid(Journal);
    }

    [Fact]
    public async Task A_succeeded_operation_cannot_then_fail_or_the_reverse()
    {
        OperationId succeeded = await Session.StartNewOperationAsync();
        await Session.AppendAsync(new OpSucceeded(succeeded, Receipt, EffectCertainty.Committed));
        OperationId failed = await Session.StartNewOperationAsync();
        await Session.AppendAsync(new OpFailed(failed, Receipt, EffectCertainty.None, "AG1-JRN-003"));

        await RejectedAsync(ErrorCodes.IllegalTransition, new OpFailed(succeeded, Receipt, EffectCertainty.None, "AG1-JRN-003"));
        await RejectedAsync(ErrorCodes.IllegalTransition, new OpSucceeded(failed, Receipt, EffectCertainty.None));
    }

    [Fact]
    public async Task A_repeat_must_be_the_first_event_of_its_batch()
    {
        OperationId operation = OperationId.New(Journal.Ids);
        await Session.AppendAsync(new OpProposed(operation, "tool", Key, Action));

        await RejectedAsync(
            ErrorCodes.PreconditionViolated,
            new SessionWorkspaceMutated(),
            new OpProposed(OperationId.New(Journal.Ids), "tool", Key, Action));

        Assert.Equal(0, (await SessionRowAsync()).WorkspaceMutationSeq);
    }

    [Fact]
    public async Task A_stale_retry_conflicts_first_and_is_a_repeat_once_it_uses_the_current_version()
    {
        OperationId operation = OperationId.New(Journal.Ids);
        AppendReceipt first = await Session.AppendAsync(new OpProposed(operation, "tool", Key, Action));
        IReadOnlyList<NewEvent> retry = Session.Events(new OpProposed(OperationId.New(Journal.Ids), "tool", Key, Action));

        JournalException conflict = await Assert.ThrowsAsync<JournalException>(() =>
            Writer.AppendAsync(new AppendBatch(Session.Stream, new StreamVersion(1), retry), Ct).AsTask());
        AppendReceipt repeat = await Writer.AppendAsync(new AppendBatch(Session.Stream, Session.Version, retry), Ct);

        Assert.Equal(ErrorCodes.ConcurrencyConflict, conflict.Code);
        Assert.True(repeat.WasReplay);
        Assert.Equal(first.FirstSeq, repeat.FirstSeq);
    }
}
