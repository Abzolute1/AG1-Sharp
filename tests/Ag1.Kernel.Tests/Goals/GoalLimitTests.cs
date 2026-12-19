using System.Globalization;
using Ag1.Contracts.Events;
using Ag1.Contracts.Model;
using Ag1.Domain.Authority;
using Ag1.Domain.Errors;
using Ag1.Domain.Ids;
using Ag1.Domain.Primitives;
using Ag1.Domain.Providers.Pricing;
using Ag1.Kernel.Goals;
using Ag1.Kernel.Sessions;
using Ag1.Kernel.Tests.Support;
using Ag1.Kernel.Turns;
using Ag1.Testing.Models;
using Ag1.Testing.Tools;
using static Ag1.Kernel.Tests.Support.CheckBench;
using static Ag1.Kernel.Tests.Support.CompletionBench;

namespace Ag1.Kernel.Tests.Goals;

/// <summary>
/// A goal's limits are optional and only pause it (the owner, 2026-12-05, row D-P8-115): a goal with no limit runs until it is done; the
/// default follows what the model costs; a limit reached pauses the goal, which the owner gives more or lets go on without limit, its
/// spend kept; the owner pauses a goal at any time, its turn stopped at once and its clock standing still, across a restart, and
/// resumes it with the harness's continuation; no limit on a priced model is the owner's to choose; the stall guards still stop a
/// goal that has no limit.
/// </summary>
public sealed class GoalLimitTests
{
    private static readonly ModelPrice Priced = new("USD", [new PricePeriod(null, null, new TokenRates(4_000_000, 20_000_000, 200_000, 5_000_000, 8_000_000))]);

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static GoalSpec Goal(GoalBudgets? budgets = null) => new("Tidy the notes", [], GoalMode.Direct, Budgets: budgets);

    /// <summary>A look that changes nothing, each one of its own so the repetition guard never sees two alike.</summary>
    private static IReadOnlyList<ModelEvent> Look(int number) => Call("ls", "{\"path\":\"look" + number.ToString(CultureInfo.InvariantCulture) + "\"}");

    private static IReadOnlyList<ModelEvent> Write(int number) =>
        Call("write", "{\"path\":\"notes/n" + number.ToString(CultureInfo.InvariantCulture) + ".txt\",\"content\":\"x\",\"expectedSha256\":\"absent\"}");

    private static string Said(ModelRequest request) => request.Messages.OfType<UserMessage>().Last().Text;

    private static string Tail(ModelRequest request) => request.Messages.OfType<TailMessage>().Last().Text;

    /// <summary>The tail's budget line.</summary>
    private static string Budget(ModelRequest request) =>
        Tail(request).Split('\n').Select(static line => line.Trim()).Single(static line => line.StartsWith("budget: ", StringComparison.Ordinal));

    private static async Task<KernelBench> BenchAsync(ReactiveModel model, bool continuing = false, ModelPrice? price = null, bool metered = false)
    {
        KernelBench bench = await KernelBench.CreateAsync();
        bench.Options = bench.Options with
        {
            ContinueGoals = continuing,
            Metered = metered ? new MeteredModel("someone", "some-model", price) : null,
        };
        await AutonomousAsync(bench, model, "dotnet.exe");
        bench.Tools.Files["README.md"] = "# Notes\n";
        return bench;
    }

    [Fact]
    public async Task A_goal_with_no_limit_runs_past_what_were_once_the_largest_limits_of_tokens_and_time_until_it_completes()
    {
        // 41 hours of work and 25 million tokens, past the 40 hours and 20 million that were once the most; then both checks pass and
        // it completes. (Its requests and tool calls are counted the same way, and the journal takes limits past their old maximum.)
        KernelBench? running = null;
        var model = new ReactiveModel(
            _ =>
            {
                running!.Journal.Clock.Advance(TimeSpan.FromHours(41));
                return [.. Write(1).Where(static part => part is not Usage and not Stop), new Usage(Input: 25_000_000, Output: 20), new Stop(StopReason.ToolUse)];
            },
            _ => Check("build"),
            _ => Check("test"),
            requests => Complete(Receipts(requests)),
            _ => ModelScript.Say("Done."));
        await using KernelBench bench = await BenchAsync(model, continuing: true);
        running = bench;
        bench.Tools.Files["App.csproj"] = string.Empty;
        bench.Tools.On("check", call => ScriptedToolHost.RunAsync(call, "Passed!\n", exitCode: 0));
        SessionActor session = await bench.StartSessionAsync();

        TurnResult last = await session.StartGoalAsync(Goal(GoalBudgets.Unlimited), Ct);

        IReadOnlyList<EventPayload> events = await AllEventsAsync(bench, session.SessionId);
        Assert.Equal(GoalBudgets.Unlimited, Assert.Single(events.OfType<GoalStarted>()).Budgets);
        Assert.Empty(events.OfType<GoalStalled>());
        Assert.Empty(events.OfType<GoalPaused>());
        Assert.Single(events.OfType<GoalCompleted>());
        Assert.Equal(TurnOutcome.EndTurn, last.Outcome);

        // The model sees no arbitrary spend figures for a fully unlimited goal: Qwen 4 treated the leading number in
        // "3/no limit" as a cap during a live supervised run and began conserving tool calls.
        string spent = Budget(model.Requests[1]);
        Assert.Equal("budget: unrestricted", spent);
    }

    [Fact]
    public async Task The_default_follows_what_the_model_costs_and_an_explicit_choice_wins()
    {
        // Priced: Standard. Free, or with no known price: Overnight. Not known to the kernel at all: Standard, as before.
        Assert.Equal(GoalSpec.DefaultBudgets, await StartedWithAsync(metered: true, Priced, budgets: null));
        Assert.Equal(GoalSpec.OvernightBudgets, await StartedWithAsync(metered: true, ModelPrice.Nothing, budgets: null));
        Assert.Equal(GoalSpec.OvernightBudgets, await StartedWithAsync(metered: true, price: null, budgets: null));
        Assert.Equal(GoalSpec.DefaultBudgets, await StartedWithAsync(metered: false, price: null, budgets: null));
        GoalBudgets chosen = GoalSpec.DefaultBudgets with { ToolCalls = 40 };
        Assert.Equal(chosen, await StartedWithAsync(metered: true, ModelPrice.Nothing, chosen));
        Assert.Equal(GoalBudgets.Unlimited, await StartedWithAsync(metered: true, Priced, GoalBudgets.Unlimited));
    }

    [Fact]
    public async Task No_limit_on_a_priced_model_is_the_owners_to_start_and_the_default_rule_is_open_to_everyone()
    {
        var model = new ReactiveModel(_ => ModelScript.Say("Fine."), _ => ModelScript.Say("Fine."));
        await using KernelBench bench = await BenchAsync(model, price: Priced, metered: true);
        SessionActor session = await bench.StartSessionAsync();

        Ag1Exception refused = await Assert.ThrowsAsync<Ag1Exception>(() => session.StartGoalAsync(Goal(GoalSpec.DefaultBudgets with { Tokens = GoalBudgets.NoLimit }), owner: false, Ct));
        Assert.Equal(ErrorCodes.RoleNotPermitted, refused.Code);
        Assert.Contains("is the owner's to start", refused.Message, StringComparison.Ordinal);
        Assert.Empty((await bench.EventsAsync(session.SessionId)).OfType<GoalStarted>());
        Assert.Empty(model.Requests);

        await session.StartGoalAsync(Goal(), owner: false, Ct);
        Assert.Equal(GoalSpec.DefaultBudgets, Assert.Single((await bench.EventsAsync(session.SessionId)).OfType<GoalStarted>()).Budgets);
    }

    [Fact]
    public async Task A_limit_reached_pauses_the_goal_which_resumes_only_with_more_and_keeps_what_it_spent()
    {
        var model = new ReactiveModel(
            _ => Call("read", """{"path":"README.md"}"""),
            _ => Call("read", """{"path":"b.md"}"""),
            _ => Call("read", """{"path":"c.md"}"""),
            _ => Call("read", """{"path":"README.md"}"""),
            _ => ModelScript.Say("More done."));
        await using KernelBench bench = await BenchAsync(model);
        bench.Tools.Files["b.md"] = "b";
        bench.Tools.Files["c.md"] = "c";
        SessionActor session = await bench.StartSessionAsync();
        var owner = new Owner(bench, session.SessionId);

        TurnResult paused = await session.StartGoalAsync(Goal(GoalSpec.DefaultBudgets with { ToolCalls = 3 }), Ct);
        Ag1Exception prompt = await Assert.ThrowsAsync<Ag1Exception>(() => session.PromptAsync("go on", Ct));
        string bare = (await Assert.ThrowsAsync<Ag1Exception>(() => session.ResumeGoalAsync(owner.AskAsync, Ct))).Message;
        string same = (await Assert.ThrowsAsync<Ag1Exception>(() => session.ResumeGoalAsync(owner.AskAsync, GoalSpec.DefaultBudgets with { ToolCalls = 3 }, Ct))).Message;
        MalformedValueException zero = await Assert.ThrowsAsync<MalformedValueException>(() => session.ResumeGoalAsync(owner.AskAsync, GoalSpec.DefaultBudgets with { ToolCalls = 0 }, Ct));

        Assert.Equal((TurnOutcome.Failed, ErrorCodes.GoalStalled), (paused.Outcome, paused.Error));
        Assert.Contains("(it reached a limit of its budget)", prompt.Message, StringComparison.Ordinal);
        Assert.Contains("cannot resume: it paused at a limit of its budget; add more to it, or continue without limit", bare, StringComparison.Ordinal);
        Assert.Contains("cannot resume: a limit of its budget is still reached", same, StringComparison.Ordinal);
        Assert.Contains("at least 1", zero.Message, StringComparison.Ordinal);
        Assert.Empty(owner.Asked);

        // Add more: as much again; the owner is asked once, about exactly these limits; the spend stays.
        GoalBudgets more = GoalSpec.DefaultBudgets with { ToolCalls = 6 };
        GoalId goal = await session.ResumeGoalAsync(owner.AskAsync, more, Ct);
        await session.PromptAsync("go on", Ct);

        IReadOnlyList<EventPayload> events = await bench.EventsAsync(session.SessionId);
        Assert.Equal(new GoalResumed(goal, more), Assert.Single(events.OfType<GoalResumed>()));
        Assert.Equal(OwnerDecisionDigest.Resume(goal, nameof(StallReason.BudgetExhausted), (more.Tokens, more.WallClockMs, more.ToolCalls, more.ModelRequests)), Assert.Single(owner.Asked).ActionDigest);
        Assert.Contains(owner.Asked[0].Fields, static field => field is { Label: "New limits", Value: "2,000,000 tokens, 240 minutes of work, 6 tool calls, 300 model requests" });
        Assert.Contains("tool calls 3/6", Tail(model.Requests[3]), StringComparison.Ordinal);
        Assert.Equal(new GoalStalled(goal, StallReason.BudgetExhausted), Assert.Single(events.OfType<GoalStalled>()));
    }

    [Fact]
    public async Task Continue_without_limit_lifts_every_limit_and_the_goal_goes_on_past_where_it_paused()
    {
        var model = new ReactiveModel(
            _ => Call("read", """{"path":"README.md"}"""),
            _ => Call("read", """{"path":"b.md"}"""),
            _ => Call("read", """{"path":"c.md"}"""),
            _ => Call("read", """{"path":"README.md"}"""),
            _ => Call("read", """{"path":"b.md"}"""),
            _ => ModelScript.Say("More done."));
        await using KernelBench bench = await BenchAsync(model);
        bench.Tools.Files["b.md"] = "b";
        bench.Tools.Files["c.md"] = "c";
        SessionActor session = await bench.StartSessionAsync();
        var owner = new Owner(bench, session.SessionId);

        await session.StartGoalAsync(Goal(GoalSpec.DefaultBudgets with { ToolCalls = 2 }), Ct);
        GoalId goal = await session.ResumeGoalAsync(owner.AskAsync, GoalBudgets.Unlimited, Ct);
        TurnResult after = await session.PromptAsync("go on", Ct);

        IReadOnlyList<EventPayload> events = await bench.EventsAsync(session.SessionId);
        Assert.Equal(TurnOutcome.EndTurn, after.Outcome);
        Assert.Equal(new GoalResumed(goal, GoalBudgets.Unlimited), Assert.Single(events.OfType<GoalResumed>()));
        Assert.Contains(owner.Asked[0].Fields, static field => field is { Label: "New limits", Value: "tokens: no limit, time: no limit, tool calls: no limit, model requests: no limit" });
        Assert.Equal("budget: unrestricted", Budget(model.Requests[2]));
        // The read the limit held back is asked again after the resume, and the two after it, all past the old limit of two calls.
        Assert.Equal(3, events.SkipWhile(static payload => payload is not GoalResumed).OfType<BudgetReserved>().Count(static reserved => reserved.Kind == BudgetKind.ToolCall));
        Assert.Equal(6, model.Requests.Count);
        Assert.Single(events.OfType<GoalStalled>());
    }

    [Fact]
    public async Task A_request_the_goal_cannot_pay_for_is_not_sent_and_pauses_the_goal_at_its_limit_with_what_it_needed()
    {
        var model = new ReactiveModel(_ => ModelScript.Say("Asked once the owner added more."));
        await using KernelBench bench = await BenchAsync(model);
        SessionActor session = await bench.StartSessionAsync();
        var owner = new Owner(bench, session.SessionId);

        TurnResult result = await session.StartGoalAsync(Goal(GoalSpec.DefaultBudgets with { Tokens = 10_000 }), Ct);

        IReadOnlyList<EventPayload> events = await bench.EventsAsync(session.SessionId);
        GoalStalled stalled = Assert.Single(events.OfType<GoalStalled>());
        Assert.Empty(model.Requests);
        Assert.Empty(events.OfType<TurnModelRequested>());
        Assert.Empty(events.OfType<BudgetReserved>());
        Assert.Equal(StallReason.BudgetExhausted, stalled.Reason);
        Assert.True(stalled.Needed > 10_000, "the pause does not say what the request needed");
        Assert.Equal((TurnOutcome.Failed, ErrorCodes.GoalStalled), (result.Outcome, result.Error));

        // Without a limit on tokens it goes on.
        await session.ResumeGoalAsync(owner.AskAsync, GoalSpec.DefaultBudgets with { Tokens = GoalBudgets.NoLimit }, Ct);
        Assert.Equal(TurnOutcome.EndTurn, (await session.PromptAsync("go on", Ct)).Outcome);
        Assert.Single(model.Requests);
    }

    [Fact]
    public async Task Pause_stops_the_running_turn_at_once_nothing_runs_until_resume_and_resume_continues_with_the_harnesss_turn()
    {
        SessionActor? running = null;
        Task<GoalId>? pausing = null;
        var model = new ReactiveModel(
            _ => Look(1),
            _ =>
            {
                pausing = running!.PauseGoalAsync(Ct);
                return Look(2);
            },
            _ => Look(3),
            _ => ModelScript.Say("One."),
            _ => ModelScript.Say("Two."),
            _ => ModelScript.Say("Three."),
            _ => ModelScript.Say("Four."));
        await using KernelBench bench = await BenchAsync(model, continuing: true);
        SessionActor session = await bench.StartSessionAsync();
        running = session;
        var owner = new Owner(bench, session.SessionId);

        TurnResult stopped = await session.StartGoalAsync(Goal(), Ct);
        GoalId goal = await pausing!;
        Ag1Exception prompt = await Assert.ThrowsAsync<Ag1Exception>(() => session.PromptAsync("go on", Ct));
        Ag1Exception again = await Assert.ThrowsAsync<Ag1Exception>(() => session.PauseGoalAsync(Ct));
        Ag1Exception idle = await Assert.ThrowsAsync<Ag1Exception>(() => session.ContinueGoalAsync(Ct));

        Assert.Equal(TurnOutcome.Cancelled, stopped.Outcome);
        Assert.Equal(2, model.Requests.Count);
        IReadOnlyList<EventPayload> events = await bench.EventsAsync(session.SessionId);
        Assert.Equal(new GoalPaused(goal), Assert.Single(events.OfType<GoalPaused>()));
        Assert.Equal([TurnOutcome.Cancelled], events.OfType<TurnEnded>().Select(static ended => ended.Outcome));
        Assert.Empty(events.OfType<GoalAbandoned>());
        Assert.Contains("is paused (the user paused it)", prompt.Message, StringComparison.Ordinal);
        Assert.Equal(ErrorCodes.GoalPhaseInvalid, again.Code);
        Assert.Equal(ErrorCodes.GoalPhaseInvalid, idle.Code);

        await session.ResumeGoalAsync(owner.AskAsync, Ct);
        TurnResult continued = await session.ContinueGoalAsync(Ct);

        OwnerQuestion asked = Assert.Single(owner.Asked);
        Assert.Equal(OwnerDecisionDigest.Resume(goal, "Paused"), asked.ActionDigest);
        Assert.Contains(asked.Fields, static field => field is { Label: "Paused because", Value: "the user paused it" });
        Assert.StartsWith(GoalDriver.Marker, Said(model.Requests[2]), StringComparison.Ordinal);
        Assert.Contains("Budget left: 298 model requests", Said(model.Requests[2]), StringComparison.Ordinal);

        // The harness carried it on until three bare answers in a row: the guards are as they were.
        Assert.Equal(TurnOutcome.EndTurn, continued.Outcome);
        Assert.Equal(7, model.Requests.Count);
        Assert.Single((await bench.EventsAsync(session.SessionId)).OfType<GoalResumed>());
    }

    [Fact]
    public async Task A_paused_goal_stays_paused_across_a_restart_and_its_clock_stands_still_while_it_waits()
    {
        await using KernelBench bench = await KernelBench.CreateAsync();
        SessionActor? running = null;
        Task<GoalId>? pausing = null;
        var model = new ReactiveModel(
            _ =>
            {
                bench.Journal.Clock.Advance(TimeSpan.FromMinutes(10));
                return Look(1);
            },
            _ =>
            {
                pausing = running!.PauseGoalAsync(Ct);
                return Look(2);
            },
            _ => ModelScript.Say("Back at it."));
        bench.Options = bench.Options with { ContinueGoals = true };
        await AutonomousAsync(bench, model, "dotnet.exe");
        SessionActor session = await bench.StartSessionAsync();
        running = session;

        await session.StartGoalAsync(Goal(GoalSpec.DefaultBudgets with { WallClockMs = 3_600_000 }), Ct);
        GoalId goal = await pausing!;

        // Five hours later, after a restart, it is still paused, and its hour of work is not spent.
        bench.Journal.Clock.Advance(TimeSpan.FromHours(5));
        await bench.CrashAndRestartAsync();
        session = await bench.OpenSessionAsync(session.SessionId);
        await session.ResumeAsync(Ct);
        Ag1Exception prompt = await Assert.ThrowsAsync<Ag1Exception>(() => session.PromptAsync("go on", Ct));
        await session.ResumeGoalAsync(new Owner(bench, session.SessionId).AskAsync, Ct);
        await session.ContinueGoalAsync(Ct);

        Assert.Contains("is paused (the user paused it)", prompt.Message, StringComparison.Ordinal);
        string continued = Said(model.Requests[2]);
        Assert.StartsWith(GoalDriver.Marker, continued, StringComparison.Ordinal);
        Assert.Contains("50 minutes.", continued, StringComparison.Ordinal);
        Assert.Contains("time 600s/3600s", Tail(model.Requests[2]), StringComparison.Ordinal);
        Assert.Equal(new GoalPaused(goal), Assert.Single((await bench.EventsAsync(session.SessionId)).OfType<GoalPaused>()));
    }

    [Fact]
    public async Task A_goal_with_no_limit_that_makes_no_progress_still_stalls_and_one_with_nothing_to_do_is_still_left()
    {
        var looking = new ReactiveModel([.. Enumerable.Range(1, 40).Select(static number => (Func<IReadOnlyList<ModelRequest>, IReadOnlyList<ModelEvent>>)(_ => Look(number)))]);
        await using KernelBench bench = await BenchAsync(looking, continuing: true);
        bench.Options = bench.Options with { MaxRequestsPerTurn = 3 };
        SessionActor session = await bench.StartSessionAsync();

        await session.StartGoalAsync(Goal(GoalBudgets.Unlimited), Ct);

        Assert.Equal(StallReason.NoProgress, Assert.Single((await bench.EventsAsync(session.SessionId)).OfType<GoalStalled>()).Reason);
        Assert.Equal(9, looking.Requests.Count);

        var answering = new ReactiveModel(_ => ModelScript.Say("One."), _ => ModelScript.Say("Two."), _ => ModelScript.Say("Three."), _ => ModelScript.Say("Four."));
        await using KernelBench quiet = await BenchAsync(answering, continuing: true);
        SessionActor other = await quiet.StartSessionAsync();

        await other.StartGoalAsync(Goal(GoalBudgets.Unlimited), Ct);

        Assert.Equal(3, answering.Requests.Count);
        Assert.Empty((await quiet.EventsAsync(other.SessionId)).OfType<GoalStalled>());
    }

    private static async Task<GoalBudgets> StartedWithAsync(bool metered, ModelPrice? price, GoalBudgets? budgets)
    {
        var model = new ReactiveModel(_ => ModelScript.Say("Fine."));
        await using KernelBench bench = await BenchAsync(model, price: price, metered: metered);
        SessionActor session = await bench.StartSessionAsync();
        await session.StartGoalAsync(Goal(budgets), Ct);
        return Assert.Single((await bench.EventsAsync(session.SessionId)).OfType<GoalStarted>()).Budgets;
    }

    /// <summary>Every event of the session's stream, page after page: a long goal holds more than one page.</summary>
    private static async Task<IReadOnlyList<EventPayload>> AllEventsAsync(KernelBench bench, SessionId session)
    {
        var all = new List<EventPayload>();
        await using Journal.JournalReader reader = bench.Journal.OpenReader();
        StreamVersion after = StreamVersion.Empty;
        while (true)
        {
            IReadOnlyList<Domain.Ports.JournalEvent> page = await reader.ReadStreamAsync(StreamId.ForSession(session), after, Journal.JournalReader.MaxPageSize, Ct);
            if (page.Count == 0)
            {
                return all;
            }

            all.AddRange(page.Select(static one => EventRegistry.Decode(one.Type, one.SchemaVersion, one.Payload.Span)));
            after = new StreamVersion(page[^1].StreamSeq);
        }
    }

    /// <summary>An owner who approves every question, journaling it and the grant as the Host does.</summary>
    private sealed class Owner(KernelBench bench, SessionId session)
    {
        public List<OwnerQuestion> Asked { get; } = [];

        public async Task<ControlConsumption> AskAsync(OwnerQuestion question, CancellationToken _)
        {
            Asked.Add(question);
            var id = ApprovalId.New(bench.Journal.Ids);
            await bench.AppendToSessionAsync(session, new ApprovalControlRequested(id, question.Subject, question.ActionDigest, question.PolicyRevision), new ApprovalGranted(id));
            return new ControlConsumption(id, question.ActionDigest);
        }
    }
}
