using Ag1.Contracts.Events;
using Ag1.Domain.Errors;
using Ag1.Domain.Ids;
using Ag1.Domain.Policy;
using Ag1.Kernel.Goals;
using Ag1.Kernel.Sessions;
using Ag1.Kernel.Tests.Support;
using Ag1.Kernel.Turns;
using Ag1.Testing.Models;
using static Ag1.Kernel.Tests.Support.CheckBench;

namespace Ag1.Kernel.Tests.Goals;

/// <summary>
/// A goal's budget ledger (design spec P4.4 contract 11; plan revision 47, design notes
/// B1 to B8, R1 to R6): every model request is reserved before it is sent and settled with what it used, every tool
/// call is reserved when it starts and settled with its outcome, what is left is kept for verification (F-6), a goal
/// at a limit pauses and runs nothing more, and a request the goal cannot pay for is never sent (row D-P8-115: it pauses the goal).
/// </summary>
public sealed class BudgetTests
{
    private const string Write = """{"path":"notes.txt","content":"changed","expectedSha256":"absent"}""";

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static GoalSpec Goal(GoalBudgets? budgets = null) => new("Tidy the notes", [], GoalMode.Direct, Budgets: budgets);

    [Fact]
    public async Task A_request_is_reserved_in_the_batch_that_sends_it_and_a_call_when_it_starts_and_both_are_settled_with_their_outcome()
    {
        var model = new ReactiveModel(_ => Call("read", """{"path":"README.md"}"""), _ => Call("write", Write), _ => ModelScript.Say("Done."));
        await using KernelBench bench = await AutonomousBenchAsync(model);
        SessionActor session = await bench.StartSessionAsync();

        await session.StartGoalAsync(Goal(), Ct);

        IReadOnlyList<EventPayload> events = await bench.EventsAsync(session.SessionId);
        GoalId goal = Assert.Single(events.OfType<GoalStarted>()).GoalId;

        // The first request: reserved right before it leaves, with its estimate, its allowance and the margin; settled with the usage.
        int requested = Index(events, static payload => payload is TurnModelRequested { Request: 1 });
        BudgetReserved request = Assert.IsType<BudgetReserved>(events[requested - 1]);
        ContextCompiled compiled = events.OfType<ContextCompiled>().First();
        Assert.Equal((goal, BudgetClass.Normal, BudgetKind.ModelRequest), (request.GoalId, request.Class, request.Kind));
        long output = bench.Options.MaxOutputTokens;
        Assert.Equal((compiled.Stats.EstimatedTokens, output, (long)BudgetArithmetic.Margin), (request.EstimatedInput!.Value, request.MaximumOutput!.Value, request.Margin!.Value));
        Assert.Equal(compiled.Stats.EstimatedTokens + output + BudgetArithmetic.Margin, request.Tokens);
        int responded = Index(events, static payload => payload is TurnModelResponded { Request: 1 });
        Assert.Equal(new BudgetSettled(request.ReservationId, 120), events[responded + 1]);

        // The read is verification, the write ordinary work; the write's own preview reserves nothing (R6).
        BudgetReserved[] calls = [.. events.OfType<BudgetReserved>().Where(static reserved => reserved.Kind == BudgetKind.ToolCall)];
        Assert.Equal([("read", BudgetClass.Verification), ("write", BudgetClass.Normal)], calls.Select(call => (KindOf(events, call), call.Class)));
        foreach (BudgetReserved call in calls)
        {
            int started = Index(events, payload => payload is OpStarted one && one.OperationId == call.OperationId);
            Assert.Same(call, events[started + 1]);
            int settled = Index(events, payload => payload is BudgetSettled one && one.ReservationId == call.ReservationId);
            Assert.True(events[settled - 1] is OpSucceeded succeeded && succeeded.OperationId == call.OperationId);
            Assert.Equal(0, ((BudgetSettled)events[settled]).Tokens);
        }

        Assert.Equal(3, events.OfType<BudgetReserved>().Count(static reserved => reserved.Kind == BudgetKind.ModelRequest));
        // The third request's tail: two requests settled at what they used (120 each), two tool calls.
        Assert.Contains("budget: tokens 240/2000000, model requests 2/300, tool calls 2/500, time 0s/14400s", Tail(model, 2), StringComparison.Ordinal);
    }

    [Fact]
    public async Task Once_ordinary_work_reaches_its_ceiling_only_verification_runs_and_the_tail_says_so()
    {
        // Ten tool calls: two are the verification reserve, so the ninth ordinary call is denied and a read still runs.
        var steps = new List<Func<IReadOnlyList<Contracts.Model.ModelRequest>, IReadOnlyList<Contracts.Model.ModelEvent>>>();
        for (int index = 0; index < 9; index++)
        {
            string path = $"f{index}.txt";
            steps.Add(_ => Call("write", "{\"path\":\"" + path + "\",\"content\":\"x\",\"expectedSha256\":\"absent\"}"));
        }

        steps.Add(_ => Call("read", """{"path":"f0.txt"}"""));
        steps.Add(_ => ModelScript.Say("Done."));
        var model = new ReactiveModel([.. steps]);
        await using KernelBench bench = await AutonomousBenchAsync(model);
        SessionActor session = await bench.StartSessionAsync();

        await session.StartGoalAsync(Goal(new GoalBudgets(2_000_000, 14_400_000, ToolCalls: 10, ModelRequests: 300)), Ct);

        IReadOnlyList<EventPayload> events = await bench.EventsAsync(session.SessionId);
        Assert.Equal("VerificationBudgetOnly", Assert.Single(events.OfType<OpDenied>()).Reason);
        Assert.Equal(8, events.OfType<BudgetReserved>().Count(static reserved => reserved is { Kind: BudgetKind.ToolCall, Class: BudgetClass.Normal }));
        Assert.Single(events.OfType<BudgetReserved>(), static reserved => reserved is { Kind: BudgetKind.ToolCall, Class: BudgetClass.Verification });
        Assert.DoesNotContain("only verification remains", Tail(model, 7), StringComparison.Ordinal);
        Assert.Contains("tool calls 8/10", Tail(model, 8), StringComparison.Ordinal);
        Assert.Contains("only verification remains of the budget: check, complete, find, grep, ls, read, repo, task_state, todo", Tail(model, 8), StringComparison.Ordinal);
        Assert.Empty(events.OfType<GoalStalled>());
    }

    [Fact]
    public async Task A_settlement_that_reaches_a_limit_stalls_the_goal_in_its_batch_the_turn_ends_and_no_prompt_is_taken()
    {
        var model = new ReactiveModel(
            _ => Call("read", """{"path":"README.md"}"""),
            _ => Call("read", """{"path":"b.md"}"""),
            _ => Call("read", """{"path":"c.md"}"""),
            _ => ModelScript.Say("Never asked."));
        await using KernelBench bench = await AutonomousBenchAsync(model);
        bench.Tools.Files["b.md"] = "b";
        bench.Tools.Files["c.md"] = "c";
        SessionActor session = await bench.StartSessionAsync();

        TurnResult result = await session.StartGoalAsync(Goal(new GoalBudgets(2_000_000, 14_400_000, ToolCalls: 3, ModelRequests: 300)), Ct);
        Ag1Exception refused = await Assert.ThrowsAsync<Ag1Exception>(() => session.PromptAsync("go on", Ct));

        IReadOnlyList<EventPayload> events = await bench.EventsAsync(session.SessionId);
        BudgetSettled last = events.OfType<BudgetSettled>().Last();
        int stalled = Index(events, static payload => payload is GoalStalled);
        Assert.Same(last, events[stalled - 1]);
        Assert.Equal(StallReason.BudgetExhausted, ((GoalStalled)events[stalled]).Reason);
        Assert.Equal(3, model.Requests.Count);
        Assert.Equal((TurnOutcome.Failed, ErrorCodes.GoalStalled), (result.Outcome, result.Error));
        Assert.Equal(ErrorCodes.GoalPhaseInvalid, refused.Code);
        Assert.Contains("is paused (it reached a limit of its budget); the session takes no prompt until the user resumes the goal or cancels it", refused.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Time_keeps_its_reserve_for_verification_and_at_its_limit_stalls_the_goal_and_refuses_the_call()
    {
        await using KernelBench bench = await KernelBench.CreateAsync();
        var model = new ReactiveModel(
            _ =>
            {
                bench.Journal.Clock.Advance(TimeSpan.FromMinutes(210));
                return Call("write", Write);
            },
            _ => Call("read", """{"path":"README.md"}"""),
            _ =>
            {
                bench.Journal.Clock.Advance(TimeSpan.FromMinutes(31));
                return Call("read", """{"path":"README.md"}""");
            },
            _ => ModelScript.Say("Never asked."));
        await ConfigureAsync(bench, model);
        SessionActor session = await bench.StartSessionAsync();

        TurnResult result = await session.StartGoalAsync(Goal(), Ct);

        IReadOnlyList<EventPayload> events = await bench.EventsAsync(session.SessionId);
        Assert.Equal("VerificationBudgetOnly", Assert.Single(events.OfType<OpDenied>()).Reason);
        Assert.Single(events.OfType<OpSucceeded>(), payload => string.Equals(KindOf(events, payload.OperationId), "read", StringComparison.Ordinal));
        Assert.Equal(StallReason.BudgetExhausted, Assert.Single(events.OfType<GoalStalled>()).Reason);
        OpProposed refused = Assert.Single(events.OfType<OpProposed>(), static proposed => string.Equals(proposed.Kind, "read.refused", StringComparison.Ordinal));
        Assert.Equal(ErrorCodes.GoalStalled.Value, Assert.Single(events.OfType<OpFailed>(), failed => failed.OperationId == refused.OperationId).ErrorCode);
        Assert.Equal(3, model.Requests.Count);
        Assert.Equal((TurnOutcome.Failed, ErrorCodes.GoalStalled), (result.Outcome, result.Error));
    }

    [Fact]
    public async Task A_request_the_goal_cannot_pay_for_is_not_sent_and_pauses_the_goal_at_its_limit()
    {
        var model = new ReactiveModel(_ => ModelScript.Say("Never asked."));
        await using KernelBench bench = await AutonomousBenchAsync(model);
        SessionActor session = await bench.StartSessionAsync();

        TurnResult result = await session.StartGoalAsync(Goal(new GoalBudgets(Tokens: 10_000, 14_400_000, 500, 300)), Ct);

        IReadOnlyList<EventPayload> events = await bench.EventsAsync(session.SessionId);
        Assert.Empty(model.Requests);
        Assert.Empty(events.OfType<TurnModelRequested>());
        Assert.Empty(events.OfType<BudgetReserved>());
        // Row D-P8-115: the goal pauses at its limit, saying what the request needed, and waits for the owner to add more.
        Assert.Equal(StallReason.BudgetExhausted, Assert.Single(events.OfType<GoalStalled>()).Reason);
        Assert.Equal((TurnOutcome.Failed, ErrorCodes.GoalStalled), (result.Outcome, result.Error));
    }

    [Fact]
    public async Task A_request_that_never_reported_its_usage_is_unresolved_and_the_fourth_stalls_the_goal()
    {
        var steps = new List<Func<IReadOnlyList<Contracts.Model.ModelRequest>, IReadOnlyList<Contracts.Model.ModelEvent>>>();
        for (int turn = 0; turn < 4; turn++)
        {
            string text = $"Item {turn}.";
            steps.Add(_ => Call("todo", "{\"op\":\"add\",\"text\":\"" + text + "\"}"));
            steps.Add(static _ => throw new ProviderException(ErrorCodes.ProviderUnavailable, "The provider is down."));
        }

        var model = new ReactiveModel([.. steps]);
        await using KernelBench bench = await AutonomousBenchAsync(model);
        SessionActor session = await bench.StartSessionAsync();

        await session.StartGoalAsync(Goal(), Ct);
        for (int turn = 1; turn < 4; turn++)
        {
            await session.PromptAsync("again", Ct);
        }

        IReadOnlyList<EventPayload> events = await bench.EventsAsync(session.SessionId);
        BudgetUnresolved[] unresolved = [.. events.OfType<BudgetUnresolved>()];
        Assert.Equal(4, unresolved.Length);
        // Each in the batch that ends its turn, before turn.ended; the fourth with the stall it owes.
        foreach (BudgetUnresolved unanswered in unresolved[..^1])
        {
            Assert.IsType<TurnEnded>(events[Index(events, payload => ReferenceEquals(payload, unanswered)) + 1]);
        }

        int stalled = Index(events, static payload => payload is GoalStalled);
        Assert.Same(unresolved[^1], events[stalled - 1]);
        Assert.Equal(StallReason.UsageUnresolved, ((GoalStalled)events[stalled]).Reason);
        Assert.IsType<TurnEnded>(events[stalled + 1]);
        Assert.Equal(ErrorCodes.GoalPhaseInvalid, (await Assert.ThrowsAsync<Ag1Exception>(() => session.PromptAsync("again", Ct))).Code);
    }

    [Fact]
    public async Task A_request_whose_input_the_provider_read_from_its_cache_is_charged_those_tokens_at_a_tenth()
    {
        // Audit of 2026-12-02, G4: 100,000 input tokens of which 90,000 were cache reads cost 10,000 + 9,000 + the output.
        var model = new ReactiveModel(_ => [new Contracts.Model.TextDelta("Done."), new Contracts.Model.Usage(Input: 100_000, Output: 500, CachedInput: 90_000), new Contracts.Model.Stop(Contracts.Model.StopReason.EndTurn)]);
        await using KernelBench bench = await AutonomousBenchAsync(model);
        SessionActor session = await bench.StartSessionAsync();

        await session.StartGoalAsync(Goal(), Ct);

        IReadOnlyList<EventPayload> events = await bench.EventsAsync(session.SessionId);
        TurnModelResponded responded = Assert.Single(events.OfType<TurnModelResponded>());
        Assert.Equal((100_000, 90_000), (responded.InputTokens, responded.CachedInputTokens));
        Assert.Equal(10_000 + 9_000 + 500, Assert.Single(events.OfType<BudgetSettled>()).Tokens);
    }

    private static async Task<KernelBench> AutonomousBenchAsync(ReactiveModel model)
    {
        KernelBench bench = await KernelBench.CreateAsync();
        await ConfigureAsync(bench, model);
        return bench;
    }

    private static async Task ConfigureAsync(KernelBench bench, ReactiveModel model)
    {
        bench.ModelOverride = model;
        bench.Tools.Files["README.md"] = "# Notes\n";
        await bench.SetModeAsync(SessionMode.Autonomous);
    }

    private static string Tail(ReactiveModel model, int request) => model.Requests[request].Messages.OfType<Contracts.Model.TailMessage>().Last().Text;

    private static string KindOf(IReadOnlyList<EventPayload> events, BudgetReserved call) => KindOf(events, call.OperationId!.Value);

    private static string KindOf(IReadOnlyList<EventPayload> events, OperationId operation) =>
        events.OfType<OpProposed>().Single(proposed => proposed.OperationId == operation).Kind;
}
