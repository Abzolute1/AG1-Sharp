using System.Text;
using Ag1.Contracts.Events;
using Ag1.Contracts.Model;
using Ag1.Domain.Errors;
using Ag1.Domain.Ids;
using Ag1.Domain.Policy;
using Ag1.Kernel.Goals;
using Ag1.Kernel.Sessions;
using Ag1.Kernel.Tests.Support;
using Ag1.Testing.Models;
using static Ag1.Kernel.Tests.Support.CheckBench;

namespace Ag1.Kernel.Tests.Goals;

/// <summary>
/// <c>submit_plan</c> (design spec P4.4 contract 16; plan revision 43, G4, R5, R5b; drafts of 2026-12-10): the plan is drafted in
/// the journal step by step, then submitted once proposed and before the user is asked; the user's approval is its acceptance,
/// recorded after the outcome in its batch, and moves the goal to executing; a denial, or nobody to ask, rejects it and the goal plans
/// again; outside planning the call is refused and nobody is asked; a submission always asks, in every mode.
/// </summary>
public sealed class PlanTests
{
    private const string Steps = """{"op":"add","items":[{"text":"Rewrite notes.txt","produces":["notes.txt"],"check":"findstr tidy notes.txt","expect":"tidy"}]}""";

    private const string Submit = """{"op":"submit","title":"Tidy the notes"}""";

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static GoalSpec Planned => new("Tidy the notes", [], GoalMode.PlanFirst);

    [Fact]
    public async Task An_approved_plan_is_accepted_after_its_outcome_and_the_goal_executes_and_can_change_the_workspace()
    {
        var model = new ReactiveModel(
            _ => Call("submit_plan", Steps),
            _ => Call("submit_plan", Submit),
            _ => Call("write", """{"path":"notes.txt","content":"tidy","expectedSha256":"absent"}"""),
            _ => ModelScript.Say("Done."));
        await using KernelBench bench = await KernelBench.CreateAsync();
        await AutonomousAsync(bench, model, "dotnet.exe");
        bench.Presenter.Approve();
        SessionActor session = await bench.StartSessionAsync();

        await session.StartGoalAsync(Planned, Ct);

        IReadOnlyList<EventPayload> events = await bench.EventsAsync(session.SessionId);
        GoalId goal = Assert.Single(events.OfType<GoalStarted>()).GoalId;

        // The draft is recorded whole by the call that adds its step, which asks nobody.
        Assert.Equal(PlanCalls.DraftKind, events.OfType<OpProposed>().First(static proposed => proposed.Kind.StartsWith("submit_plan", StringComparison.Ordinal)).Kind);
        PlanDrafted drafted = Assert.Single(events.OfType<PlanDrafted>(), drafted => !drafted.Plan.Contains("\"title\"", StringComparison.Ordinal));
        Assert.Contains("\"id\":\"S1\"", drafted.Plan, StringComparison.Ordinal);

        OperationId submit = events.OfType<OpProposed>().Single(static proposed => proposed.Kind is "submit_plan").OperationId;
        int proposedAt = Index(events, payload => payload is OpProposed proposed && proposed.OperationId == submit);

        // The title the submission gave is drafted in the batch that submits, right after the proposal.
        Assert.Contains("\"title\":\"Tidy the notes\"", Assert.IsType<PlanDrafted>(events[proposedAt + 1]).Plan, StringComparison.Ordinal);
        var submitted = (GoalPlanSubmitted)events[proposedAt + 2];
        Assert.Equal((goal, submit), (submitted.GoalId, submitted.OperationId));

        // The plan stored is the draft's canonical JSON, which the action digest binds.
        await using (Stream stored = await bench.Writer.Blobs.OpenReadAsync(submitted.PlanDigest, Ct))
        {
            using var reader = new StreamReader(stored);
            string plan = await reader.ReadToEndAsync(Ct);
            Assert.Equal(Encoding.UTF8.GetString(Ag1.Domain.Canonical.CanonicalJson.Canonicalize(Encoding.UTF8.GetBytes(plan))), plan);
            Assert.Contains("\"check\":\"findstr tidy notes.txt\"", plan, StringComparison.Ordinal);
        }

        int succeeded = Index(events, payload => payload is OpSucceeded outcome && outcome.OperationId == submit);
        Assert.IsType<BudgetSettled>(events[succeeded + 1]);
        Assert.IsType<GuardObserved>(events[succeeded + 2]);
        Assert.Equal(new PlanAccepted(goal, submitted.PlanId), events[succeeded + 3]);

        // The user was shown the whole plan, step by step, and asked because a plan is accepted by an answer.
        var view = Assert.Single(bench.Presenter.Shown);
        Assert.Equal([AskReason.PlanAcceptance], view.Reasons);
        Assert.Equal(
            [("Plan", "Tidy the notes"), ("Step S1", "Rewrite notes.txt\nproduces: notes.txt\ncheck: findstr tidy notes.txt (output contains \"tidy\")")],
            view.Fields.Select(static field => (field.Label, field.Value)));

        Assert.Equal("tidy", bench.Tools.Files["notes.txt"]);
        Assert.Contains("the user accepted the plan; the goal is executing", Result(model, 2), StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_denied_plan_is_rejected_the_goal_plans_again_and_the_same_draft_changed_can_be_accepted()
    {
        var model = new ReactiveModel(
            _ => Call("submit_plan", Steps),
            _ => Call("submit_plan", Submit),
            _ => Call("submit_plan", """{"op":"update","id":"S1","text":"Rewrite one line of notes.txt"}"""),
            _ => Call("submit_plan", Submit),
            _ => ModelScript.Say("Planned."));
        await using KernelBench bench = await KernelBench.CreateAsync();
        await AutonomousAsync(bench, model, "dotnet.exe");
        bench.Presenter.Deny().Approve();
        SessionActor session = await bench.StartSessionAsync();

        await session.StartGoalAsync(Planned, Ct);

        IReadOnlyList<EventPayload> events = await bench.EventsAsync(session.SessionId);
        GoalPlanSubmitted[] plans = [.. events.OfType<GoalPlanSubmitted>()];
        Assert.Equal(2, plans.Length);
        int denied = Index(events, payload => payload is OpDenied refusal && refusal.OperationId == plans[0].OperationId);
        Assert.Equal(new PlanRejected(plans[0].GoalId, plans[0].PlanId), events[denied + 1]);
        Assert.Equal(new PlanAccepted(plans[1].GoalId, plans[1].PlanId), Assert.Single(events.OfType<PlanAccepted>()));
        Assert.Contains("The user rejected the plan; nothing was changed.", Result(model, 2), StringComparison.Ordinal);
        Assert.Equal("Rewrite one line of notes.txt", bench.Presenter.Shown[1].Fields[1].Value.Split('\n')[0]);
    }

    [Fact]
    public async Task With_nobody_to_ask_the_plan_is_rejected_with_why_and_the_goal_stays_planned()
    {
        var model = new ReactiveModel(_ => Call("submit_plan", Steps), _ => Call("submit_plan", Submit), _ => ModelScript.Say("Waiting."));
        await using KernelBench bench = await KernelBench.CreateAsync();
        await AutonomousAsync(bench, model, "dotnet.exe");
        bench.Presenter.IsAttached = false;
        SessionActor session = await bench.StartSessionAsync();

        await session.StartGoalAsync(Planned, Ct);

        IReadOnlyList<EventPayload> events = await bench.EventsAsync(session.SessionId);
        Assert.Equal("Headless", Assert.Single(events.OfType<OpDenied>()).Reason);
        Assert.Equal("the plan could not be put to the user: Headless", Assert.Single(events.OfType<PlanRejected>()).Reason);
        Assert.Empty(events.OfType<PlanAccepted>());
        Assert.Contains("[planning]", model.Requests[2].Messages.OfType<TailMessage>().Last().Text, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Outside_planning_a_plan_is_refused_and_nobody_is_asked()
    {
        var model = new ReactiveModel(
            _ => Call("submit_plan", Submit),
            _ => ModelScript.Say("No goal."),
            _ => Call("submit_plan", Steps),
            _ => ModelScript.Say("Direct."));
        await using KernelBench bench = await KernelBench.CreateAsync();
        await AutonomousAsync(bench, model, "dotnet.exe");
        SessionActor session = await bench.StartSessionAsync();

        await session.PromptAsync("plan it", Ct);
        await session.StartGoalAsync(Planned with { Mode = GoalMode.Direct }, Ct);

        Assert.Empty(bench.Presenter.Shown);
        IReadOnlyList<EventPayload> events = await bench.EventsAsync(session.SessionId);
        Assert.Equal(2, events.OfType<OpProposed>().Count(static proposed => proposed.Kind is PlanCalls.RefusedKind));
        Assert.All(events.OfType<OpFailed>(), static failed => Assert.Equal(ErrorCodes.ToolUnknown.Value, failed.ErrorCode));
        Assert.Empty(events.OfType<PlanDrafted>());
        Assert.Empty(events.OfType<GoalPlanSubmitted>());
        Assert.Contains("submit_plan is offered only while a goal is being planned; there is no plan to submit now. Go on with the work.", Result(model, 1), StringComparison.Ordinal);
        Assert.Contains("submit_plan is offered only while a goal is being planned", Result(model, 3), StringComparison.Ordinal);
    }
}
