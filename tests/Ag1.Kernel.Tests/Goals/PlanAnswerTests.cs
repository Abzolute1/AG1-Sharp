using Ag1.Contracts.Events;
using Ag1.Contracts.Model;
using Ag1.Domain.Authority;
using Ag1.Domain.Policy;
using Ag1.Domain.StateMachines;
using Ag1.Kernel.Goals;
using Ag1.Kernel.Sessions;
using Ag1.Kernel.Tests.Support;
using Ag1.Testing.Models;
using static Ag1.Kernel.Tests.Support.CheckBench;

namespace Ag1.Kernel.Tests.Goals;

/// <summary>
/// How a plan-first goal goes on without the owner at the keyboard (2026-12-10): the harness carries a goal that drafts its plan from turn
/// to turn; a plan the owner rejects with words goes back to the model with them, and the goal drafts it again; a plan nobody accepted
/// and nobody spoke of leaves the goal waiting; and a goal started with its plan accepted by rule is never asked about it.
/// </summary>
public sealed class PlanAnswerTests
{
    private const string Steps =
        """{"op":"add","items":[{"text":"Write the store","produces":["src/store.js"],"check":"node --test test/store.test.js","expect":"pass 3"}]}""";

    private const string Submit = """{"op":"submit","title":"Build the store"}""";

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task A_plan_the_owner_rejects_with_words_goes_back_to_the_model_with_them_and_the_goal_drafts_it_again()
    {
        var model = new ReactiveModel(
            _ => Call("submit_plan", Steps),
            _ => Call("submit_plan", Submit),
            _ => ModelScript.Say("I will split it."),
            _ => Call("submit_plan", Submit),
            _ => ModelScript.Say("Accepted."));
        (KernelBench bench, SessionActor session) = await StartAsync(model);
        await using KernelBench owned = bench;
        bench.Presenter
            .Then(static (view, _) => ValueTask.FromResult(new ApprovalAnswer(view.ApprovalId, view.ActionDigest, ApprovalDecision.Deny, Reason: "Split the store step in two")))
            .Approve();

        await session.StartGoalAsync(new GoalSpec("Build the store", [], GoalMode.PlanFirst), Ct);

        IReadOnlyList<EventPayload> events = await bench.EventsAsync(session.SessionId);
        Assert.Equal("the user said: Split the store step in two", events.OfType<PlanRejected>().Single().Reason);
        Assert.Contains("The user rejected the plan; nothing was changed.", Result(model, 2), StringComparison.Ordinal);
        Assert.Contains("the user rejected the plan; the user said: Split the store step in two | revise the draft for it, then send op submit again", Tail(model.Requests[2]), StringComparison.Ordinal);

        // The turn ended while the goal drafted: the harness carried it on, and the second plan was accepted.
        Assert.StartsWith(GoalDriver.Marker + " The goal's plan is not submitted yet", Said(model.Requests[3]), StringComparison.Ordinal);
        Assert.Contains("The draft has 1 steps.", Said(model.Requests[3]), StringComparison.Ordinal);
        Assert.Null(Assert.Single(events.OfType<PlanAccepted>()).ByRule);
        Assert.Equal(2, bench.Presenter.Shown.Count);
    }

    [Fact]
    public async Task A_plan_nobody_accepted_and_nobody_spoke_of_leaves_the_goal_waiting_for_the_owner()
    {
        var model = new ReactiveModel(
            _ => Call("submit_plan", Steps),
            _ => Call("submit_plan", Submit),
            _ => ModelScript.Say("Waiting for you."));
        (KernelBench bench, SessionActor session) = await StartAsync(model);
        await using KernelBench owned = bench;
        bench.Presenter.Deny();

        await session.StartGoalAsync(new GoalSpec("Build the store", [], GoalMode.PlanFirst), Ct);

        Assert.Contains("the user rejected the plan without a word", Tail(model.Requests[2]), StringComparison.Ordinal);
        Assert.Equal(3, model.Requests.Count);
        Assert.Equal(GoalPhase.Planning, session.Record.ActiveGoal!.Phase);
        Assert.True(GoalDriver.Unanswered(session.Record.ActiveGoal));
    }

    [Fact]
    public async Task A_goal_started_with_its_plan_accepted_by_rule_is_never_asked_and_the_acceptance_is_recorded_as_by_rule()
    {
        var model = new ReactiveModel(
            _ => Call("submit_plan", Steps),
            _ => ModelScript.Say("Still reading."),
            _ => Call("submit_plan", Submit),
            _ => ModelScript.Say("Working."));
        (KernelBench bench, SessionActor session) = await StartAsync(model);
        await using KernelBench owned = bench;

        await session.StartGoalAsync(new GoalSpec("Build the store", [], GoalMode.PlanFirst, PlanByRule: true), Ct);

        IReadOnlyList<EventPayload> events = await bench.EventsAsync(session.SessionId);
        Assert.True(Assert.Single(events.OfType<PlanAccepted>()).ByRule);
        Assert.Empty(bench.Presenter.Shown);
        Assert.Contains("the plan passed the harness's checks and is accepted by the rule the user chose", Result(model, 3), StringComparison.Ordinal);
        Assert.StartsWith(GoalDriver.Marker + " The goal's plan is not submitted yet", Said(model.Requests[2]), StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_plan_that_waits_while_the_access_mode_changes_is_asked_again_and_not_recorded_as_rejected()
    {
        var model = new ReactiveModel(
            _ => Call("submit_plan", Steps),
            _ => Call("submit_plan", Submit),
            _ => ModelScript.Say("Accepted."));
        (KernelBench bench, SessionActor session) = await StartAsync(model);
        await using KernelBench owned = bench;
        var voided = new TaskCompletionSource<int>(TaskCreationOptions.RunContinuationsAsynchronously);
        bench.Presenter
            .NeverAnswer(before: async _ =>
            {
                await bench.SetModeAsync(SessionMode.Interactive);
                PolicyDocument changed = (await PolicyReader.LoadAsync(bench.Reader, Ct)).Item1;
                voided.TrySetResult(await session.PolicyChangedAsync(changed));
            })
            .Approve();

        await session.StartGoalAsync(new GoalSpec("Build the store", [], GoalMode.PlanFirst), Ct);

        IReadOnlyList<EventPayload> events = await bench.EventsAsync(session.SessionId);
        Assert.Equal(1, await voided.Task);
        Assert.Equal(VoidReason.PolicyChanged, Assert.Single(events.OfType<ApprovalVoided>()).Reason);
        Assert.Empty(events.OfType<OpVoided>());
        Assert.Empty(events.OfType<PlanRejected>());
        Assert.Equal(2, events.OfType<ApprovalRequested>().Count());
        Assert.Single(events.OfType<PlanAccepted>());
        Assert.Equal(2, bench.Presenter.Shown.Count);
    }

    private static async Task<(KernelBench Bench, SessionActor Session)> StartAsync(ReactiveModel model)
    {
        KernelBench bench = await KernelBench.CreateAsync();
        bench.Options = bench.Options with { ContinueGoals = true };
        await AutonomousAsync(bench, model, "dotnet.exe");
        return (bench, await bench.StartSessionAsync());
    }

    private static string Said(ModelRequest request) => request.Messages.OfType<UserMessage>().Last().Text;

    private static string Tail(ModelRequest request) => request.Messages.OfType<TailMessage>().Last().Text;
}
