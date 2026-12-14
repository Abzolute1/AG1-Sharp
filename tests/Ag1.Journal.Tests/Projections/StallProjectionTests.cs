using Ag1.Contracts.Events;
using Ag1.Domain.Errors;
using Ag1.Domain.Ids;
using Ag1.Domain.Policy;
using Ag1.Domain.Primitives;
using Ag1.Journal.Rows;
using Ag1.Journal.Tests.Support;

namespace Ag1.Journal.Tests.Projections;

/// <summary>
/// The stall signal and <c>goal.stalled</c> (design spec P4.4 contracts 11 and 12; plan revision 35, schema 6 D7):
/// a turn of a session with an active goal ends with its three-part triple or none, and one without leaves the count; three
/// turns in a row with the same triple stall an executing goal in the same batch; a goal stalls only from executing or
/// verifying, and only for a reason its tables hold.
/// </summary>
public sealed class StallProjectionTests : GoalJournalTest
{
    private static readonly Sha256Digest Prompt = Sha256Digest.Compute("prompt"u8);
    private static readonly Sha256Digest Surface = Sha256Digest.Compute("tool surface"u8);
    private static readonly Sha256Digest Status = Sha256Digest.Compute("verification status"u8);
    private static readonly Sha256Digest Progress = Sha256Digest.Compute("progress"u8);
    private static readonly Sha256Digest MoreProgress = Sha256Digest.Compute("more progress"u8);

    [Fact]
    public async Task Three_turns_in_a_row_with_the_same_triple_stall_the_goal_in_the_batch_of_the_third()
    {
        GoalId goal = await StartGoalAsync();
        await TurnAsync(Progress);
        await TurnAsync(Progress);
        TurnId third = await StartTurnAsync();

        await RejectedAsync(ErrorCodes.PreconditionViolated, Ended(third, Progress));
        await RejectedAsync(ErrorCodes.PreconditionViolated, Ended(third, Progress), new GoalStalled(goal, StallReason.Repetition));
        await Session.AppendAsync(Ended(third, Progress), new GoalStalled(goal, StallReason.NoProgress));

        GoalRow stalled = await GoalAsync(goal);
        Assert.Equal((GoalPhase.Stalled, StallReason.NoProgress, 3), (stalled.Phase, stalled.StallReason, stalled.StallCount));
        await RejectedAsync(ErrorCodes.IllegalTransition, new GoalStalled(goal, StallReason.NoProgress));
        JournalAssert.Valid(Journal);
    }

    [Fact]
    public async Task A_different_triple_starts_the_count_again()
    {
        GoalId goal = await StartGoalAsync();
        await TurnAsync(Progress);
        await TurnAsync(Progress);
        await TurnAsync(MoreProgress);
        GoalRow counted = await GoalAsync(goal);
        await TurnAsync(MoreProgress);

        Assert.Equal(1, counted.StallCount);
        Assert.Equal(2, (await GoalAsync(goal)).StallCount);
        Assert.Equal(TripleOf(MoreProgress), counted.StallTriple);
    }

    [Fact]
    public async Task A_turn_of_a_goal_ends_with_all_three_parts_of_its_triple_or_none()
    {
        await StartGoalAsync();
        TurnId turn = await StartTurnAsync();

        await RejectedAsync(ErrorCodes.PayloadInvalid, new TurnEnded(turn, TurnOutcome.EndTurn, Revision, Status));
        await RejectedAsync(ErrorCodes.PayloadInvalid, new TurnEnded(turn, TurnOutcome.EndTurn, SourceRevision: Revision, Progress: Progress));
        await RejectedAsync(ErrorCodes.PayloadInvalid, new TurnEnded(turn, TurnOutcome.EndTurn, VerificationStatus: Status, Progress: Progress));
        await RejectedAsync(ErrorCodes.PayloadInvalid, new TurnEnded(turn, TurnOutcome.Interrupted, Revision));
        await Session.AppendAsync(new TurnEnded(turn, TurnOutcome.Interrupted));
    }

    [Theory]
    [InlineData(TurnOutcome.EndTurn)]
    [InlineData(TurnOutcome.Failed)]
    [InlineData(TurnOutcome.Cancelled)]
    [InlineData(TurnOutcome.MaxTokens)]
    public async Task A_turn_of_a_goal_without_its_triple_leaves_the_count_as_it_was(TurnOutcome outcome)
    {
        // Audit 2026-12-02 G10: the Kernel gives the triple only to a turn that ended normally and ran a tool call.
        GoalId goal = await StartGoalAsync();
        await TurnAsync(Progress);
        await TurnAsync(Progress);
        TurnId uncounted = await StartTurnAsync();

        await Session.AppendAsync(new TurnEnded(uncounted, outcome));

        Assert.Equal((GoalPhase.Executing, 2, TripleOf(Progress)), ((await GoalAsync(goal)).Phase, (await GoalAsync(goal)).StallCount, (await GoalAsync(goal)).StallTriple));
    }

    [Fact]
    public async Task A_turn_of_a_session_without_a_goal_carries_no_triple()
    {
        TurnId turn = await StartTurnAsync();

        await RejectedAsync(ErrorCodes.PayloadInvalid, Ended(turn, Progress));
        await Session.AppendAsync(new TurnEnded(turn, TurnOutcome.EndTurn));
    }

    [Fact]
    public async Task A_turn_that_recovery_interrupts_leaves_the_count_as_it_was()
    {
        GoalId goal = await StartGoalAsync();
        await TurnAsync(Progress);
        await TurnAsync(Progress);
        await StartTurnAsync();

        await ReopenAsync();
        await Session.AppendAsync(new SessionResumed());
        Assert.Equal(2, (await GoalAsync(goal)).StallCount);
        TurnId next = await StartTurnAsync();

        await RejectedAsync(ErrorCodes.PreconditionViolated, Ended(next, Progress));
        await Session.AppendAsync(Ended(next, Progress), new GoalStalled(goal, StallReason.NoProgress));
        JournalAssert.Valid(Journal);
    }

    [Fact]
    public async Task A_planned_goal_counts_its_triple_but_cannot_stall()
    {
        GoalId goal = await StartGoalAsync(GoalMode.PlanFirst);
        await TurnAsync(Progress);
        await TurnAsync(Progress);
        await TurnAsync(Progress);

        GoalRow planned = await GoalAsync(goal);
        Assert.Equal((GoalPhase.Planning, 3), (planned.Phase, planned.StallCount));
        await RejectedAsync(ErrorCodes.IllegalTransition, new GoalStalled(goal, StallReason.NoProgress));
    }

    [Fact]
    public async Task A_goal_stalls_only_for_a_reason_its_tables_hold()
    {
        GoalId goal = await StartGoalAsync();

        await RejectedAsync(ErrorCodes.PreconditionViolated, new GoalStalled(goal, StallReason.NoProgress));
        await RejectedAsync(ErrorCodes.PreconditionViolated, new GoalStalled(goal, StallReason.Repetition));
        await RejectedAsync(ErrorCodes.PreconditionViolated, new GoalStalled(goal, StallReason.BudgetExhausted));
        await RejectedAsync(ErrorCodes.PreconditionViolated, new GoalStalled(goal, StallReason.UsageUnresolved));
        await RejectedAsync(ErrorCodes.PayloadInvalid, new GoalStalled(goal, StallReason.None));
        await RejectedAsync(ErrorCodes.EntityNotFound, new GoalStalled(GoalId.New(Journal.Ids), StallReason.NoProgress));

        // The wall clock is the stamped time since the goal started.
        Journal.Clock.Advance(TimeSpan.FromMilliseconds(Defaults.WallClockMs - 1));
        await RejectedAsync(ErrorCodes.PreconditionViolated, new GoalStalled(goal, StallReason.BudgetExhausted));
        Journal.Clock.Advance(TimeSpan.FromMilliseconds(1));
        await Session.AppendAsync(new GoalVerifying(goal), new GoalStalled(goal, StallReason.BudgetExhausted));

        Assert.Equal((GoalPhase.Stalled, StallReason.BudgetExhausted), ((await GoalAsync(goal)).Phase, (await GoalAsync(goal)).StallReason));
    }

    [Fact]
    public async Task The_goal_of_a_closed_session_does_not_stall()
    {
        GoalId goal = await StartGoalAsync();
        Journal.Clock.Advance(TimeSpan.FromMilliseconds(Defaults.WallClockMs));
        await Session.AppendAsync(new SessionClosed());

        await RejectedAsync(ErrorCodes.PreconditionViolated, new GoalStalled(goal, StallReason.BudgetExhausted));
    }

    /// <summary>What the journal keeps of a triple: SHA-256 of its three parts in order.</summary>
    private static Sha256Digest TripleOf(Sha256Digest progress) => Sha256Digest.Compute([.. Revision.ToArray(), .. Status.ToArray(), .. progress.ToArray()]);

    private static TurnEnded Ended(TurnId turn, Sha256Digest progress) => new(turn, TurnOutcome.EndTurn, Revision, Status, progress);

    private async Task<TurnId> StartTurnAsync()
    {
        TurnId turn = TurnId.New(Journal.Ids);
        await Session.AppendAsync(new TurnStarted(turn, Prompt, 6, Surface, Session.Policy));
        return turn;
    }

    private async Task TurnAsync(Sha256Digest progress) => await Session.AppendAsync(Ended(await StartTurnAsync(), progress));
}
