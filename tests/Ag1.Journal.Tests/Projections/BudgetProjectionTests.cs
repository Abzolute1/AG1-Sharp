using Ag1.Contracts.Events;
using Ag1.Domain.Containment;
using Ag1.Domain.Errors;
using Ag1.Domain.Ids;
using Ag1.Domain.Policy;
using Ag1.Domain.Ports;
using Ag1.Domain.Primitives;
using Ag1.Journal.Rows;
using Ag1.Journal.Tests.Support;
using Ag1.Testing.Journals;

namespace Ag1.Journal.Tests.Projections;

/// <summary>
/// A goal's budget ledger (design spec P4.4 contract 11, fixed rule F-6; plan revision 35, schema 6 D10): every
/// model request and tool call is reserved in the shape of what it pays for; no reservation takes a dimension over its
/// limit, and ordinary work never takes one into the 15 % verification reserve; a settled request is charged what was
/// reported, everything else in full; a goal that reaches a limit or carries a fourth unresolved reservation stalls in
/// the same batch; and recovery leaves every unsettled reservation unresolved.
/// </summary>
public sealed class BudgetProjectionTests : GoalJournalTest
{
    private static readonly Sha256Digest Prompt = Sha256Digest.Compute("prompt"u8);
    private static readonly Sha256Digest Surface = Sha256Digest.Compute("tool surface"u8);

    [Fact]
    public async Task A_model_request_and_a_tool_call_are_reserved_and_closed_and_stay_charged()
    {
        GoalId goal = await StartGoalAsync();
        TurnId turn = await StartTurnAsync();
        OperationId operation = await Session.ProposeAsync();
        BudgetReserved request = Model(goal, turn, input: 6_000, output: 4_000);
        BudgetReserved call = Tool(goal, operation, BudgetClass.Verification);

        AppendReceipt reserved = await Session.AppendAsync(request, call);
        await Session.AppendAsync(new BudgetSettled(request.ReservationId, 13_000));
        AppendReceipt closed = await Session.AppendAsync(new BudgetUnresolved(call.ReservationId));

        IReadOnlyList<BudgetEntryRow> rows = await BudgetAsync(goal);
        Assert.Equal(
            [
                new BudgetEntryRow(request.ReservationId, goal, BudgetClass.Normal, BudgetKind.ModelRequest, null, turn, 12_048, BudgetState.Settled, 13_000, reserved.FirstSeq, new Seq(closed.FirstSeq.Value - 1)),
                new BudgetEntryRow(call.ReservationId, goal, BudgetClass.Verification, BudgetKind.ToolCall, operation, null, 0, BudgetState.Unresolved, null, reserved.LastSeq, closed.FirstSeq),
            ],
            rows);
        JournalAssert.Valid(Journal);
    }

    [Fact]
    public async Task A_reservation_has_the_shape_of_what_it_pays_for()
    {
        OperationId before = await Session.ProposeAsync();
        GoalId goal = await StartGoalAsync();
        TurnId turn = await StartTurnAsync();
        OperationId operation = await Session.ProposeAsync();
        BudgetReserved request = Model(goal, turn, input: 100, output: 100);
        BudgetReserved call = Tool(goal, operation);

        await RejectedAsync(ErrorCodes.PayloadInvalid, call with { Class = BudgetClass.None });
        await RejectedAsync(ErrorCodes.PayloadInvalid, call with { Kind = BudgetKind.None });
        await RejectedAsync(ErrorCodes.PayloadInvalid, call with { Tokens = -1 });
        await RejectedAsync(ErrorCodes.PayloadInvalid, call with { TurnId = turn });
        await RejectedAsync(ErrorCodes.PayloadInvalid, call with { OperationId = null });
        await RejectedAsync(ErrorCodes.PayloadInvalid, call with { Margin = BudgetArithmetic.Margin });
        await RejectedAsync(ErrorCodes.PayloadInvalid, call with { EstimatedInput = 1 });
        await RejectedAsync(ErrorCodes.PayloadInvalid, call with { MaximumOutput = 1 });
        await RejectedAsync(ErrorCodes.PayloadInvalid, request with { Margin = 1_024 });
        await RejectedAsync(ErrorCodes.PayloadInvalid, request with { Margin = null });
        await RejectedAsync(ErrorCodes.PayloadInvalid, request with { Tokens = request.Tokens + 1 });
        await RejectedAsync(ErrorCodes.PayloadInvalid, request with { EstimatedInput = null });
        await RejectedAsync(ErrorCodes.PayloadInvalid, request with { MaximumOutput = null });
        await RejectedAsync(ErrorCodes.PayloadInvalid, request with { EstimatedInput = -1, Tokens = 99 + BudgetArithmetic.Margin });
        await RejectedAsync(ErrorCodes.PayloadInvalid, request with { MaximumOutput = -1, Tokens = 99 + BudgetArithmetic.Margin });
        await RejectedAsync(ErrorCodes.PayloadInvalid, request with { TurnId = null });
        await RejectedAsync(ErrorCodes.PayloadInvalid, request with { OperationId = operation });
        await RejectedAsync(ErrorCodes.EntityNotFound, request with { TurnId = TurnId.New(Journal.Ids) });
        await RejectedAsync(ErrorCodes.EntityNotFound, call with { OperationId = OperationId.New(Journal.Ids) });
        await RejectedAsync(ErrorCodes.PreconditionViolated, call with { OperationId = before });
        await RejectedAsync(ErrorCodes.EntityNotFound, call with { GoalId = GoalId.New(Journal.Ids) });

        await Session.AppendAsync(request, call);
        await RejectedAsync(ErrorCodes.EntityAlreadyExists, call);
        await Session.AppendAsync(new TurnEnded(turn, TurnOutcome.EndTurn, Revision, Revision, Revision));
        await RejectedAsync(ErrorCodes.PreconditionViolated, Model(goal, turn, input: 1, output: 1));
    }

    [Fact]
    public async Task Ordinary_work_never_takes_a_goal_into_its_verification_reserve()
    {
        GoalId goal = await StartGoalAsync(new GoalBudgets(100_000, 14_400_000, 4, 10));
        TurnId turn = await StartTurnAsync();
        OperationId operation = await Session.ProposeAsync();

        // Four tool calls keep one for verification; a hundred thousand tokens keep fifteen thousand.
        await Session.AppendAsync(Tool(goal, operation), Tool(goal, operation), Tool(goal, operation));
        await RejectedAsync(ErrorCodes.PreconditionViolated, Tool(goal, operation));
        await Session.AppendAsync(Model(goal, turn, input: 80_000, output: 85_000 - 80_000 - BudgetArithmetic.Margin));
        await RejectedAsync(ErrorCodes.PreconditionViolated, Model(goal, turn, input: 0, output: 0));
        await Session.AppendAsync(Tool(goal, operation, BudgetClass.Verification), Model(goal, turn, input: 0, output: 15_000 - BudgetArithmetic.Margin, BudgetClass.Verification));
        await RejectedAsync(ErrorCodes.PreconditionViolated, Tool(goal, operation, BudgetClass.Verification));
        await RejectedAsync(ErrorCodes.PreconditionViolated, Model(goal, turn, input: 0, output: 0, BudgetClass.Verification));
    }

    [Fact]
    public async Task Ordinary_work_keeps_the_reserve_of_model_requests_and_of_time()
    {
        GoalId goal = await StartGoalAsync(new GoalBudgets(2_000_000, 1_000_000, 500, 7));
        TurnId turn = await StartTurnAsync();

        // Seven model requests keep two; a wall clock of a thousand seconds keeps a hundred and fifty.
        for (int index = 0; index < 5; index++)
        {
            await Session.AppendAsync(Model(goal, turn, input: 1, output: 1));
        }

        await RejectedAsync(ErrorCodes.PreconditionViolated, Model(goal, turn, input: 1, output: 1));
        await Session.AppendAsync(Model(goal, turn, input: 1, output: 1, BudgetClass.Verification));
        await Session.AppendAsync(Model(goal, turn, input: 1, output: 1, BudgetClass.Verification));
        await RejectedAsync(ErrorCodes.PreconditionViolated, Model(goal, turn, input: 1, output: 1, BudgetClass.Verification));

        OperationId operation = await Session.ProposeAsync();
        Journal.Clock.Advance(TimeSpan.FromSeconds(850));
        await Session.AppendAsync(Tool(goal, operation));
        Journal.Clock.Advance(TimeSpan.FromMilliseconds(1));
        await RejectedAsync(ErrorCodes.PreconditionViolated, Tool(goal, operation));
        Journal.Clock.Advance(TimeSpan.FromSeconds(150) - TimeSpan.FromMilliseconds(1));
        await Session.AppendAsync(Tool(goal, operation, BudgetClass.Verification));
        Journal.Clock.Advance(TimeSpan.FromMilliseconds(1));
        await RejectedAsync(ErrorCodes.PreconditionViolated, Tool(goal, operation, BudgetClass.Verification));
    }

    [Fact]
    public async Task A_reservation_is_settled_or_left_unresolved_once_and_only_by_its_session()
    {
        GoalId goal = await StartGoalAsync();
        OperationId operation = await Session.ProposeAsync();
        BudgetReserved settled = Tool(goal, operation);
        BudgetReserved unresolved = Tool(goal, operation);
        await Session.AppendAsync(settled, unresolved);
        SessionScript other = await SessionScript.CreateAsync(Writer, Journal.Ids, Journal.Clock);

        await RejectedAsync(ErrorCodes.EntityNotFound, new BudgetSettled(ReservationId.New(Journal.Ids), 1));
        await RejectedAsync(ErrorCodes.PayloadInvalid, new BudgetSettled(settled.ReservationId, -1));
        await JournalAssert.RejectedAsync(Journal, ErrorCodes.EntityNotFound, () => other.AppendAsync(new BudgetSettled(settled.ReservationId, 1)));
        await JournalAssert.RejectedAsync(Journal, ErrorCodes.EntityNotFound, () => other.AppendAsync(new BudgetUnresolved(unresolved.ReservationId)));
        await Session.AppendAsync(new BudgetSettled(settled.ReservationId, 0), new BudgetUnresolved(unresolved.ReservationId));

        await RejectedAsync(ErrorCodes.PreconditionViolated, new BudgetSettled(settled.ReservationId, 0));
        await RejectedAsync(ErrorCodes.PreconditionViolated, new BudgetUnresolved(settled.ReservationId));
        await RejectedAsync(ErrorCodes.PreconditionViolated, new BudgetSettled(unresolved.ReservationId, 0));
        await RejectedAsync(ErrorCodes.PreconditionViolated, new BudgetUnresolved(unresolved.ReservationId));
    }

    [Fact]
    public async Task The_fourth_unresolved_reservation_stalls_the_goal_in_its_batch()
    {
        GoalId goal = await StartGoalAsync();
        OperationId operation = await Session.ProposeAsync();
        BudgetReserved[] calls = [Tool(goal, operation), Tool(goal, operation), Tool(goal, operation), Tool(goal, operation)];
        await Session.AppendAsync(calls);
        await Session.AppendAsync([.. calls.Take(3).Select(static call => new BudgetUnresolved(call.ReservationId))]);

        await RejectedAsync(ErrorCodes.PreconditionViolated, new BudgetUnresolved(calls[3].ReservationId));
        await RejectedAsync(ErrorCodes.PreconditionViolated, new BudgetUnresolved(calls[3].ReservationId), new GoalStalled(goal, StallReason.NoProgress));
        await Session.AppendAsync(new BudgetUnresolved(calls[3].ReservationId), new GoalStalled(goal, StallReason.UsageUnresolved));

        GoalRow stalled = await GoalAsync(goal);
        Assert.Equal((GoalPhase.Stalled, StallReason.UsageUnresolved), (stalled.Phase, stalled.StallReason));
        await RejectedAsync(ErrorCodes.PreconditionViolated, Tool(goal, operation, BudgetClass.Verification));
        JournalAssert.Valid(Journal);
    }

    [Fact]
    public async Task A_goal_that_reaches_a_limit_stalls_in_the_batch_that_settles_the_request()
    {
        GoalId goal = await StartGoalAsync(new GoalBudgets(1_000, 14_400_000, 4, 300));
        OperationId operation = await Session.ProposeAsync();
        BudgetReserved[] ordinary = [Tool(goal, operation), Tool(goal, operation), Tool(goal, operation)];
        await Session.AppendAsync(ordinary);
        await Session.AppendAsync(new BudgetSettled(ordinary[0].ReservationId, 400), new BudgetSettled(ordinary[1].ReservationId, 500));

        // Usage above the limit is recorded as it is: the goal has reached its limit of tokens.
        await RejectedAsync(ErrorCodes.PreconditionViolated, new BudgetSettled(ordinary[2].ReservationId, 100));
        await Session.AppendAsync(new BudgetSettled(ordinary[2].ReservationId, 100), new GoalStalled(goal, StallReason.BudgetExhausted));

        Assert.Equal((GoalPhase.Stalled, StallReason.BudgetExhausted), ((await GoalAsync(goal)).Phase, (await GoalAsync(goal)).StallReason));
        Assert.Equal(1_000L, (await BudgetAsync(goal)).Sum(static row => row.SettledTokens ?? 0));
    }

    [Fact]
    public async Task The_last_tool_call_of_a_goal_stalls_it_once_it_is_settled()
    {
        GoalId goal = await StartGoalAsync(new GoalBudgets(1_000, 14_400_000, 4, 300));
        OperationId operation = await Session.ProposeAsync();
        await Session.AppendAsync(Tool(goal, operation), Tool(goal, operation), Tool(goal, operation));
        BudgetReserved last = Tool(goal, operation, BudgetClass.Verification);
        await Session.AppendAsync(last);

        await RejectedAsync(ErrorCodes.PreconditionViolated, new BudgetSettled(last.ReservationId, 0));
        await RejectedAsync(ErrorCodes.PreconditionViolated, new BudgetUnresolved(last.ReservationId));
        await Session.AppendAsync(new BudgetUnresolved(last.ReservationId), new GoalStalled(goal, StallReason.BudgetExhausted));
    }

    [Fact]
    public async Task The_last_model_request_of_a_goal_stalls_it_once_it_is_settled()
    {
        GoalId goal = await StartGoalAsync(new GoalBudgets(1_000_000, 14_400_000, 500, 2));
        TurnId turn = await StartTurnAsync();
        BudgetReserved first = Model(goal, turn, input: 1, output: 1);
        BudgetReserved last = Model(goal, turn, input: 1, output: 1, BudgetClass.Verification);
        await Session.AppendAsync(first, last);

        await RejectedAsync(ErrorCodes.PreconditionViolated, new BudgetSettled(first.ReservationId, 2_050));
        await Session.AppendAsync(new BudgetSettled(first.ReservationId, 2_050), new BudgetSettled(last.ReservationId, 2_050), new GoalStalled(goal, StallReason.BudgetExhausted));
    }

    [Fact]
    public async Task A_goal_that_is_planned_carries_unresolved_reservations_without_a_stall_it_cannot_make()
    {
        GoalId goal = await StartGoalAsync(GoalMode.PlanFirst);
        OperationId operation = await Session.ProposeAsync(tier: ContainmentTier.ReadOnly);
        BudgetReserved[] calls = [Tool(goal, operation), Tool(goal, operation), Tool(goal, operation), Tool(goal, operation)];
        await Session.AppendAsync(calls);

        await Session.AppendAsync([.. calls.Select(static call => new BudgetUnresolved(call.ReservationId))]);

        Assert.Equal(GoalPhase.Planning, (await GoalAsync(goal)).Phase);
    }

    /// <summary>
    /// A tool call left reserved is settled at its interruption and charged, never unresolved (plan revisions 47 and 131, H10:
    /// a tool call is "settled at its outcome", and only a request's usage can be unknown); a goal that this brings to a limit
    /// stalls in the same batch, and one with room goes on. A model request left reserved is unresolved
    /// (<c>RecoveryPlannerTests</c>, <c>RecoveryTests</c>).
    /// </summary>
    [Fact]
    public async Task Recovery_settles_every_tool_call_left_reserved_and_stalls_the_goals_it_brings_to_a_limit()
    {
        GoalId usage = await StartGoalAsync();
        OperationId operation = await Session.ProposeAsync();
        BudgetReserved[] calls = [Tool(usage, operation), Tool(usage, operation), Tool(usage, operation), Tool(usage, operation), Tool(usage, operation)];
        await Session.AppendAsync(calls);
        await Session.AppendAsync(new BudgetUnresolved(calls[0].ReservationId), new BudgetSettled(calls[1].ReservationId, 5));

        SessionScript exhausted = await SessionScript.CreateAsync(Writer, Journal.Ids, Journal.Clock);
        GoalStarted limited = await StartedAsync() with { Budgets = new GoalBudgets(1_000, 14_400_000, 2, 300) };
        await exhausted.AppendAsync(limited);
        OperationId theirs = await exhausted.ProposeAsync();
        await exhausted.AppendAsync(new BudgetReserved(ReservationId.New(Journal.Ids), limited.GoalId, BudgetClass.Normal, BudgetKind.ToolCall, 0, OperationId: theirs));
        await exhausted.AppendAsync(new BudgetReserved(ReservationId.New(Journal.Ids), limited.GoalId, BudgetClass.Verification, BudgetKind.ToolCall, 0, OperationId: theirs));

        SessionScript calm = await SessionScript.CreateAsync(Writer, Journal.Ids, Journal.Clock);
        GoalStarted roomy = await StartedAsync();
        await calm.AppendAsync(roomy);
        OperationId mine = await calm.ProposeAsync();
        await calm.AppendAsync(new BudgetReserved(ReservationId.New(Journal.Ids), roomy.GoalId, BudgetClass.Normal, BudgetKind.ToolCall, 0, OperationId: mine));

        await ReopenAsync();

        Assert.Equal([BudgetState.Unresolved, BudgetState.Settled, BudgetState.Settled, BudgetState.Settled, BudgetState.Settled], (await BudgetAsync(usage)).Select(static row => row.State));
        Assert.Equal(GoalPhase.Executing, (await GoalAsync(usage)).Phase);
        Assert.All(await BudgetAsync(limited.GoalId), static row => Assert.Equal(BudgetState.Settled, row.State));
        Assert.Equal((GoalPhase.Stalled, StallReason.BudgetExhausted), ((await GoalAsync(limited.GoalId)).Phase, (await GoalAsync(limited.GoalId)).StallReason));
        Assert.Equal(BudgetState.Settled, Assert.Single(await BudgetAsync(roomy.GoalId)).State);
        Assert.Equal(GoalPhase.Executing, (await GoalAsync(roomy.GoalId)).Phase);
        JournalAssert.Valid(Journal);

        await ReopenAsync();
        Assert.Equal(GoalPhase.Executing, (await GoalAsync(roomy.GoalId)).Phase);
        JournalAssert.Valid(Journal);
    }

    [Fact]
    public async Task A_goal_reserves_nothing_once_it_has_stopped_or_its_session_has()
    {
        GoalId goal = await StartGoalAsync();
        OperationId operation = await Session.ProposeAsync();
        BudgetReserved open = Tool(goal, operation);
        await Session.AppendAsync(open);
        await Session.AppendAsync(new GoalAbandoned(goal, "The user stopped it."));

        await RejectedAsync(ErrorCodes.PreconditionViolated, Tool(goal, operation));
        await Session.AppendAsync(new SessionClosed());
        await RejectedAsync(ErrorCodes.PreconditionViolated, Tool(goal, operation));
        await Session.AppendAsync(new BudgetUnresolved(open.ReservationId));
    }

    private async Task<GoalId> StartGoalAsync(GoalBudgets budgets)
    {
        GoalStarted started = await StartedAsync() with { Budgets = budgets };
        await Session.AppendAsync(started);
        return started.GoalId;
    }

    private async Task<TurnId> StartTurnAsync()
    {
        TurnId turn = TurnId.New(Journal.Ids);
        await Session.AppendAsync(new TurnStarted(turn, Prompt, 6, Surface, Session.Policy));
        return turn;
    }

    private BudgetReserved Tool(GoalId goal, OperationId operation, BudgetClass kind = BudgetClass.Normal) =>
        new(ReservationId.New(Journal.Ids), goal, kind, BudgetKind.ToolCall, 0, OperationId: operation);

    private BudgetReserved Model(GoalId goal, TurnId turn, long input, long output, BudgetClass kind = BudgetClass.Normal) =>
        new(ReservationId.New(Journal.Ids), goal, kind, BudgetKind.ModelRequest, input + output + BudgetArithmetic.Margin, TurnId: turn, EstimatedInput: input, MaximumOutput: output, Margin: BudgetArithmetic.Margin);

    private async Task<IReadOnlyList<BudgetEntryRow>> BudgetAsync(GoalId goal)
    {
        await using JournalReader reader = Journal.OpenReader();
        return await reader.ListBudgetAsync(goal, Ct);
    }
}
