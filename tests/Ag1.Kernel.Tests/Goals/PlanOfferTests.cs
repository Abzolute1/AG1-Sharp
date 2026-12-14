using System.Globalization;
using Ag1.Contracts.Events;
using Ag1.Kernel.Goals;
using Ag1.Kernel.Sessions;
using Ag1.Kernel.Tests.Support;
using Ag1.Testing.Models;
using Ag1.Testing.Tools;
using static Ag1.Kernel.Tests.Support.CheckBench;

namespace Ag1.Kernel.Tests.Goals;

/// <summary>
/// The harness's one suggestion of plan first (2026-12-11): the owner's start of a large goal that is not plan first is answered with a
/// card the harness makes, origin harness, and no model request; the reply pressed or sent starts the goal so; the owner's own words go to
/// the model and start no goal. Large is 400 lines of specification files, or 8 criteria and requirements together; the tests sit at
/// both sides of each line. Off, for a plan-first goal, or for a goal the owner did not start, nothing is offered.
/// </summary>
public sealed class PlanOfferTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Theory]
    [InlineData(399, false)]
    [InlineData(400, true)]
    public async Task A_goal_is_offered_plan_first_from_400_lines_of_specification(int lines, bool offered)
    {
        var model = new ReactiveModel(_ => ModelScript.Say("Working."));
        await using KernelBench bench = await BenchAsync(model, lines);
        SessionActor session = await bench.StartSessionAsync();

        await session.StartGoalAsync(new GoalSpec("Build what SPEC.md says", [], GoalMode.Direct, Specs: ["SPEC.md"]), Ct);

        IReadOnlyList<EventPayload> events = await bench.EventsAsync(session.SessionId);
        Assert.Equal(offered, events.OfType<OfferMade>().Any());
        Assert.Equal(!offered, events.OfType<GoalStarted>().Any());
        Assert.Single(events.OfType<OpProposed>(), static proposed => proposed.Kind is SpecFiles.Kind);
        if (offered)
        {
            OfferMade offer = Assert.Single(events.OfType<OfferMade>());
            Assert.Equal(new OfferMade(offer.TurnId, "This goal is large: plan it first?", "Its specification has 400 lines. Plan first: the model reads it and drafts steps for you to accept before anything changes. Start now: it starts working at once.", ["Plan first", "Start now"], Origin: OfferOrigins.Harness, Goal: new OfferedGoal("Build what SPEC.md says", [], false, GoalSpec.DefaultBudgets, Specs: ["SPEC.md"])), offer);
            Assert.Null(OfferLimits.Problem(offer));
            Assert.Empty(model.Requests);
            Assert.Equal(TurnOutcome.EndTurn, Assert.Single(events.OfType<TurnEnded>()).Outcome);
        }
    }

    [Theory]
    [InlineData(7, false)]
    [InlineData(8, true)]
    public async Task A_goal_is_offered_plan_first_from_8_criteria_and_requirements(int terms, bool offered)
    {
        var model = new ReactiveModel(_ => ModelScript.Say("Working."));
        await using KernelBench bench = await BenchAsync(model, lines: 1);
        SessionActor session = await bench.StartSessionAsync();
        string[] criteria = [.. Enumerable.Range(1, terms).Select(static i => string.Create(CultureInfo.InvariantCulture, $"Rule {i} holds"))];

        await session.StartGoalAsync(new GoalSpec("Build the store", criteria, GoalMode.Direct), Ct);

        IReadOnlyList<EventPayload> events = await bench.EventsAsync(session.SessionId);
        Assert.Equal(offered, events.OfType<OfferMade>().Any(static offer => offer.Explanation.StartsWith("It has 8 criteria and requirements.", StringComparison.Ordinal)));
        Assert.Equal(!offered, events.OfType<GoalStarted>().Any());
    }

    [Theory]
    [InlineData("Plan first", 0, GoalMode.PlanFirst)]
    [InlineData("Start now", 1, GoalMode.Direct)]
    public async Task The_reply_pressed_starts_the_goal_as_it_says(string reply, int choice, GoalMode mode)
    {
        var model = new ReactiveModel(_ => ModelScript.Say("Working."));
        await using KernelBench bench = await BenchAsync(model, lines: 500);
        SessionActor session = await bench.StartSessionAsync();
        await session.StartGoalAsync(new GoalSpec("Build what SPEC.md says", ["It works"], GoalMode.Direct, Specs: ["SPEC.md"]), Ct);
        OfferMade offer = session.Record.Offers.Open!;

        await session.PromptAsync(reply, new OfferPick(offer.TurnId, choice), Ct);

        IReadOnlyList<EventPayload> events = await bench.EventsAsync(session.SessionId);
        GoalStarted started = Assert.Single(events.OfType<GoalStarted>());
        Assert.Equal((mode, "Build what SPEC.md says", 500), (started.Mode, started.Objective, Assert.Single(started.Specs!).Lines));
        Assert.Equal(new OfferAnswered(offer.TurnId, Assert.Single(events.OfType<OfferAnswered>()).TurnId, choice), Assert.Single(events.OfType<OfferAnswered>()));
        Assert.Single(events.OfType<OfferMade>());
        Assert.StartsWith("Goal: Build what SPEC.md says", model.Requests[0].Messages.OfType<Contracts.Model.UserMessage>().Last().Text, StringComparison.Ordinal);
    }

    [Fact]
    public async Task The_reply_sent_as_words_from_a_terminal_starts_the_goal_and_other_words_go_to_the_model()
    {
        var model = new ReactiveModel(_ => ModelScript.Say("Working."));
        await using KernelBench bench = await BenchAsync(model, lines: 500);
        SessionActor session = await bench.StartSessionAsync();
        var spec = new GoalSpec("Build what SPEC.md says", [], GoalMode.Direct, Specs: ["SPEC.md"]);
        await session.StartGoalAsync(spec, Ct);

        await session.PromptAsync("What would the plan look like?", Ct);
        await session.StartGoalAsync(spec, Ct);
        await session.PromptAsync(" Plan first ", Ct);

        IReadOnlyList<EventPayload> events = await bench.EventsAsync(session.SessionId);
        Assert.Equal([null, 0], events.OfType<OfferAnswered>().Select(static answered => answered.Choice));
        Assert.Equal("What would the plan look like?", model.Requests[0].Messages.OfType<Contracts.Model.UserMessage>().Last().Text);
        Assert.Equal(GoalMode.PlanFirst, Assert.Single(events.OfType<GoalStarted>()).Mode);
    }

    [Fact]
    public async Task The_answer_starts_the_goal_the_journal_kept_when_the_session_is_opened_again()
    {
        // 2026-12-11: the goal waits in the journal with the offer, so a session opened anew, as after a restart, starts it as before.
        var model = new ReactiveModel(_ => ModelScript.Say("Working."));
        await using KernelBench bench = await BenchAsync(model, lines: 1);
        bench.Tools.Files["App.csproj"] = string.Empty;
        SessionActor first = await bench.StartSessionAsync();
        string[] criteria = [.. Enumerable.Range(1, 8).Select(static i => string.Create(CultureInfo.InvariantCulture, $"Rule {i} holds"))];
        var requirement = new GoalRequirement("r1", "It builds", "dotnet.build");
        await first.StartGoalAsync(new GoalSpec("Build the store", criteria, GoalMode.Direct, AllowTestChanges: true, Requirements: [requirement]), Ct);
        await first.DisposeAsync();

        SessionActor again = await bench.OpenSessionAsync(first.SessionId);
        await again.PromptAsync("Plan first", Ct);

        IReadOnlyList<EventPayload> events = await bench.EventsAsync(first.SessionId);
        GoalStarted started = Assert.Single(events.OfType<GoalStarted>());
        Assert.Equal((GoalMode.PlanFirst, "Build the store", true), (started.Mode, started.Objective, started.AllowTestChanges));
        Assert.Equal(criteria, started.Criteria);
        Assert.Equal([requirement], started.Requirements!);
        Assert.Equal(0, Assert.Single(events.OfType<OfferAnswered>()).Choice);
    }

    [Fact]
    public async Task A_script_starts_a_large_goal_as_given_and_nothing_is_recorded_as_declined()
    {
        var model = new ReactiveModel(_ => ModelScript.Say("Working."));
        await using KernelBench bench = await BenchAsync(model, lines: 2_000);
        SessionActor session = await bench.StartSessionAsync();

        await session.StartGoalAsync(new GoalSpec("Build what SPEC.md says", [], GoalMode.Direct, Specs: ["SPEC.md"], NoPlanOffer: true), Ct);

        IReadOnlyList<EventPayload> events = await bench.EventsAsync(session.SessionId);
        Assert.Empty(events.OfType<OfferMade>());
        Assert.Empty(events.OfType<OfferAnswered>());
        Assert.Equal(GoalMode.Direct, Assert.Single(events.OfType<GoalStarted>()).Mode);
    }

    [Theory]
    [InlineData("off")]
    [InlineData("plan first")]
    [InlineData("not the owner")]
    public async Task Nothing_is_offered_when_the_setting_is_off_the_goal_plans_first_or_the_owner_did_not_start_it(string why)
    {
        var model = new ReactiveModel(_ => ModelScript.Say("Working."));
        await using KernelBench bench = await BenchAsync(model, lines: 2_000, on: why is not "off");
        SessionActor session = await bench.StartSessionAsync();

        await session.StartGoalAsync(new GoalSpec("Build what SPEC.md says", [], why is "plan first" ? GoalMode.PlanFirst : GoalMode.Direct, Specs: ["SPEC.md"]), owner: why is not "not the owner", Ct);

        IReadOnlyList<EventPayload> events = await bench.EventsAsync(session.SessionId);
        Assert.Empty(events.OfType<OfferMade>());
        Assert.Single(events.OfType<GoalStarted>());
    }

    private static async Task<KernelBench> BenchAsync(ReactiveModel model, int lines, bool on = true)
    {
        KernelBench bench = await KernelBench.CreateAsync();
        await AutonomousAsync(bench, model, "dotnet.exe");
        bench.Options = bench.Options with { OffersPlanFirst = () => on };
        bench.Tools.On("read", call => ValueTask.FromResult(ScriptedToolHost.Succeeded(call, $$"""{"path":"SPEC.md","sha256":"{{new string('a', 64)}}","bytes":9000,"firstLine":1,"lineCount":1,"totalLines":{{lines}},"truncated":false,"nextOffset":null,"text":"     1\trule 1\n"}""")));
        return bench;
    }
}
