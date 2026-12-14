using Ag1.Contracts.Events;
using Ag1.Domain.Errors;
using Ag1.Domain.Ids;
using Ag1.Domain.Policy;
using Ag1.Domain.Ports;
using Ag1.Domain.Primitives;
using Ag1.Domain.StateMachines;
using Ag1.Journal.Rows;
using Ag1.Journal.Tests.Support;

namespace Ag1.Journal.Tests.Projections;

/// <summary>
/// The repetition guard (design spec P4.4 contract 12; plan revision 35, schema 6 D7): a call is blocked only when
/// the guard's last 64 records within 120 s hold its tool, arguments and target twice with the same result; a second
/// block in an executing goal stalls it in the same batch; only a successful mutation in the same batch clears the
/// records of its target; and the records survive a restart.
/// </summary>
public sealed class GuardProjectionTests : GoalJournalTest
{
    private static readonly Sha256Digest Args = Sha256Digest.Compute("args"u8);
    private static readonly Sha256Digest OtherArgs = Sha256Digest.Compute("other args"u8);
    private static readonly Sha256Digest Result = Sha256Digest.Compute("result"u8);
    private static readonly Sha256Digest OtherResult = Sha256Digest.Compute("other result"u8);
    private static readonly Sha256Digest Target = Sha256Digest.Compute("target revision"u8);
    private static readonly Sha256Digest OtherTarget = Sha256Digest.Compute("other target revision"u8);

    [Fact]
    public async Task A_call_seen_twice_with_the_same_result_is_blocked_and_recorded()
    {
        AppendReceipt first = await Session.AppendAsync(Observed(), Observed());

        AppendReceipt blocked = await Session.AppendAsync(Blocked());

        IReadOnlyList<GuardObservationRow> rows = await GuardAsync();
        DateTimeOffset now = Journal.Clock.GetUtcNow();
        Assert.Equal(
            [
                new GuardObservationRow(Session.SessionId, first.FirstSeq.Value, "read", Args, Target, Result, now, Blocked: false, ClearedSeq: null),
                new GuardObservationRow(Session.SessionId, first.LastSeq.Value, "read", Args, Target, Result, now, Blocked: false, ClearedSeq: null),
                new GuardObservationRow(Session.SessionId, blocked.FirstSeq.Value, "read", Args, Target, null, now, Blocked: true, ClearedSeq: null),
            ],
            rows);
        JournalAssert.Valid(Journal);
    }

    [Fact]
    public async Task The_guard_blocks_only_what_its_records_hold_twice_with_one_result()
    {
        await Session.AppendAsync(Observed());
        await RejectedAsync(ErrorCodes.PreconditionViolated, Blocked());
        await Session.AppendAsync(Observed() with { ResultDigest = OtherResult });
        await RejectedAsync(ErrorCodes.PreconditionViolated, Blocked());
        await Session.AppendAsync(Observed() with { Tool = "grep" }, Observed() with { ArgsDigest = OtherArgs }, Observed() with { TargetRevision = OtherTarget });
        await Session.AppendAsync(Observed() with { TargetRevision = null }, Observed() with { TargetRevision = null });

        await RejectedAsync(ErrorCodes.PreconditionViolated, Blocked() with { Tool = "grep" });
        await RejectedAsync(ErrorCodes.PreconditionViolated, Blocked() with { ArgsDigest = OtherArgs });
        await RejectedAsync(ErrorCodes.PreconditionViolated, Blocked() with { TargetRevision = OtherTarget });
        await RejectedAsync(ErrorCodes.PreconditionViolated, Blocked());
        await Session.AppendAsync(Blocked() with { TargetRevision = null });
        await RejectedAsync(ErrorCodes.PayloadInvalid, Blocked() with { Tool = string.Empty });
        await RejectedAsync(ErrorCodes.PayloadInvalid, Observed() with { Tool = new string('t', 65) });
    }

    [Fact]
    public async Task A_record_older_than_two_minutes_no_longer_counts()
    {
        await Session.AppendAsync(Observed());
        Journal.Clock.Advance(TimeSpan.FromSeconds(1));
        await Session.AppendAsync(Observed());
        Journal.Clock.Advance(TimeSpan.FromSeconds(119));
        await Session.AppendAsync(Blocked());

        Journal.Clock.Advance(TimeSpan.FromMilliseconds(1));
        await RejectedAsync(ErrorCodes.PreconditionViolated, Blocked());
    }

    [Fact]
    public async Task The_guard_holds_the_last_sixty_four_records()
    {
        await Session.AppendAsync(Observed());
        await Session.AppendAsync(Observed());
        await Session.AppendAsync([.. Enumerable.Range(0, 62).Select(index => Observed() with { Tool = $"t{index}" })]);
        await Session.AppendAsync(Blocked());
        await Session.AppendAsync(Blocked());

        // A blocked call is not a record of a call that ran: two of them never stand in for what dropped out.
        await Session.AppendAsync(Observed() with { Tool = "one more" });
        await RejectedAsync(ErrorCodes.PreconditionViolated, Blocked());
    }

    [Fact]
    public async Task A_second_block_in_a_goal_stalls_it_in_the_same_batch()
    {
        GoalId goal = await StartGoalAsync();
        await Session.AppendAsync(Observed(), Observed());
        await Session.AppendAsync(Blocked());
        Assert.Equal(1, (await GoalAsync(goal)).GuardBlocks);

        await RejectedAsync(ErrorCodes.PreconditionViolated, Blocked());
        await Session.AppendAsync(Blocked(), new GoalStalled(goal, StallReason.Repetition));

        GoalRow stalled = await GoalAsync(goal);
        Assert.Equal((GoalPhase.Stalled, StallReason.Repetition, 2), (stalled.Phase, stalled.StallReason, stalled.GuardBlocks));
        JournalAssert.Valid(Journal);
    }

    [Fact]
    public async Task A_planned_goal_counts_its_blocks_but_cannot_stall()
    {
        GoalId goal = await StartGoalAsync(GoalMode.PlanFirst);
        await Session.AppendAsync(Observed(), Observed());

        await Session.AppendAsync(Blocked());
        await Session.AppendAsync(Blocked());

        Assert.Equal((GoalPhase.Planning, 2), ((await GoalAsync(goal)).Phase, (await GoalAsync(goal)).GuardBlocks));
    }

    [Fact]
    public async Task Blocks_outside_a_goal_stall_nothing()
    {
        await Session.AppendAsync(Observed(), Observed());

        await Session.AppendAsync(Blocked());
        await Session.AppendAsync(Blocked());

        Assert.Equal(2, (await GuardAsync()).Count(static row => row.Blocked));
    }

    [Fact]
    public async Task Only_a_successful_mutation_in_the_same_batch_clears_the_records_of_its_target()
    {
        await Session.AppendAsync(Observed(), Observed(), Observed() with { TargetRevision = OtherTarget }, Observed() with { TargetRevision = OtherTarget });
        OperationId read = await Session.StartNewOperationAsync("read");
        OperationId write = await Session.StartNewOperationAsync("write");
        OperationId failed = await Session.StartNewOperationAsync("edit");

        await RejectedAsync(ErrorCodes.PreconditionViolated, new GuardCleared(Target));
        await RejectedAsync(ErrorCodes.PreconditionViolated, Succeeded(read), new GuardCleared(Target));
        await RejectedAsync(ErrorCodes.PreconditionViolated, new OpFailed(failed, Result, EffectCertainty.None, "AG1-JRN-003"), new GuardCleared(Target));
        await RejectedAsync(ErrorCodes.PreconditionViolated, new GuardCleared(Target), Succeeded(write));
        AppendReceipt cleared = await Session.AppendAsync(Succeeded(write), new GuardCleared(Target));

        IReadOnlyList<GuardObservationRow> rows = await GuardAsync();
        Assert.Equal([cleared.LastSeq, cleared.LastSeq, null, null], rows.Select(static row => row.ClearedSeq));
        await RejectedAsync(ErrorCodes.PreconditionViolated, Blocked());
        await Session.AppendAsync(Blocked() with { TargetRevision = OtherTarget });
        JournalAssert.Valid(Journal);
    }

    [Fact]
    public async Task The_guard_survives_a_restart()
    {
        await Session.AppendAsync(Observed(), Observed());

        // Nothing was in flight, so the session is still active after the restart (revision 145).
        await ReopenAsync();

        await Session.AppendAsync(Blocked());
        JournalAssert.Valid(Journal);
    }

    [Fact]
    public async Task The_guard_of_a_session_that_is_not_active_records_nothing()
    {
        await Session.AppendAsync(new SessionClosed());

        await RejectedAsync(ErrorCodes.PreconditionViolated, Observed());
    }

    private static GuardObserved Observed() => new("read", Args, Result, Target);

    private static GuardBlocked Blocked() => new("read", Args, Target);

    private static OpSucceeded Succeeded(OperationId operation) => new(operation, Result, EffectCertainty.Committed);

    private async Task<IReadOnlyList<GuardObservationRow>> GuardAsync()
    {
        await using JournalReader reader = Journal.OpenReader();
        return await reader.ListGuardAsync(Session.SessionId, Ct);
    }
}
