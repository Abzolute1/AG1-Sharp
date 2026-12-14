using Ag1.Contracts.Events;
using Ag1.Domain.Authority;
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
/// The owner's way out of a stall (design spec P4.4 contracts 11 and 12; plan revision 47,
/// design notes B9, B10): requests that never reported their usage are reviewed and stay
/// charged; a goal stalled for them resumes only once they are; a goal paused at its limit resumes only with more (row
/// D-P8-115, <see cref="GoalLimitTests"/>); each answer
/// is the owner's, bound to what it was shown, and a denial changes nothing.
/// </summary>
public sealed class StallDecisionTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Unresolved_usage_is_reviewed_first_a_denial_changing_nothing_then_the_goal_resumes_and_takes_prompts_again()
    {
        var steps = new List<Func<IReadOnlyList<Contracts.Model.ModelRequest>, IReadOnlyList<Contracts.Model.ModelEvent>>>();
        for (int turn = 0; turn < 4; turn++)
        {
            string text = $"Item {turn}.";
            steps.Add(_ => Call("todo", "{\"op\":\"add\",\"text\":\"" + text + "\"}"));
            steps.Add(static _ => throw new ProviderException(ErrorCodes.ProviderUnavailable, "The provider is down."));
        }

        steps.Add(_ => ModelScript.Say("Back."));
        var model = new ReactiveModel([.. steps]);
        await using KernelBench bench = await KernelBench.CreateAsync();
        bench.ModelOverride = model;
        await bench.SetModeAsync(SessionMode.Autonomous);
        SessionActor session = await bench.StartSessionAsync();
        await session.StartGoalAsync(new GoalSpec("Tidy the notes", [], GoalMode.Direct), Ct);
        string executing = (await Assert.ThrowsAsync<Ag1Exception>(() => session.ResumeGoalAsync((_, _) => throw new InvalidOperationException("nobody is asked"), Ct))).Message;
        Assert.Contains("is executing; only a stalled or paused goal is resumed", executing, StringComparison.Ordinal);
        for (int turn = 1; turn < 4; turn++)
        {
            await session.PromptAsync("again", Ct);
        }

        var owner = new Owner(bench, session.SessionId);
        string early = (await Assert.ThrowsAsync<Ag1Exception>(() => session.ResumeGoalAsync(owner.AskAsync, Ct))).Message;
        Assert.Empty(owner.Asked);

        // A denial changes nothing.
        int before = (await bench.EventsAsync(session.SessionId)).Count;
        var denied = new Ag1Exception(ErrorCodes.ActionDenied, "The owner denied it.");
        Assert.Same(denied, await Assert.ThrowsAsync<Ag1Exception>(() => session.ResolveBudgetAsync((_, _) => Task.FromException<ControlConsumption>(denied), Ct)));
        Assert.Equal(before, (await bench.EventsAsync(session.SessionId)).Count);

        (GoalId goal, int reviewed) = await session.ResolveBudgetAsync(owner.AskAsync, Ct);
        GoalId resumed = await session.ResumeGoalAsync(owner.AskAsync, Ct);
        await session.PromptAsync("go on", Ct);

        IReadOnlyList<EventPayload> events = await bench.EventsAsync(session.SessionId);
        ReservationId[] unresolved = [.. events.OfType<BudgetUnresolved>().Select(static one => one.ReservationId)];
        Assert.Contains("4 model requests never reported their usage; review them first with 'ag1s budget resolve'", early, StringComparison.Ordinal);
        Assert.Equal((4, goal), (reviewed, resumed));
        Assert.Equal([ApprovalSubjects.BudgetResolve, ApprovalSubjects.GoalResume], owner.Asked.Select(static question => question.Subject), StringComparer.Ordinal);
        Assert.Equal(OwnerDecisionDigest.Resolve(goal, unresolved), owner.Asked[0].ActionDigest);
        Assert.Equal(OwnerDecisionDigest.Resume(goal, nameof(StallReason.UsageUnresolved)), owner.Asked[1].ActionDigest);
        Assert.Equal(4, owner.Asked[0].Fields[2].Value.Split('\n').Length);
        Assert.Contains("a model request of turn", owner.Asked[0].Fields[2].Value, StringComparison.Ordinal);
        Assert.Equal("more than three model requests never reported what they used", owner.Asked[1].Fields[2].Value);
        Assert.Equal("none", owner.Asked[1].Fields[4].Value);

        // Each answer is spent in the batch of what it pays for; nothing was refunded; the goal works again.
        Assert.Equal(new BudgetReviewed(unresolved), events[Index(events, static payload => payload is BudgetReviewed)]);
        Assert.IsType<ApprovalControlConsumed>(events[Index(events, static payload => payload is BudgetReviewed) - 1]);
        Assert.IsType<ApprovalControlConsumed>(events[Index(events, static payload => payload is GoalResumed) - 1]);
        Assert.Single(events.OfType<TurnEnded>(), static ended => ended.Outcome == TurnOutcome.EndTurn);
    }

    [Fact]
    public async Task A_goal_paused_at_its_limit_resumes_only_with_more_and_nothing_is_asked_without_a_stall_or_an_unresolved_request()
    {
        var model = new ReactiveModel(_ => Call("read", """{"path":"README.md"}"""), _ => ModelScript.Say("Never asked."));
        await using KernelBench bench = await KernelBench.CreateAsync();
        bench.ModelOverride = model;
        bench.Tools.Files["README.md"] = "# Notes\n";
        await bench.SetModeAsync(SessionMode.Autonomous);
        SessionActor session = await bench.StartSessionAsync();
        var owner = new Owner(bench, session.SessionId);

        string none = (await Assert.ThrowsAsync<Ag1Exception>(() => session.ResumeGoalAsync(owner.AskAsync, Ct))).Code.Value;
        await session.StartGoalAsync(new GoalSpec("Tidy the notes", [], GoalMode.Direct, Budgets: new GoalBudgets(2_000_000, 14_400_000, ToolCalls: 1, ModelRequests: 300)), Ct);
        string spent = (await Assert.ThrowsAsync<Ag1Exception>(() => session.ResumeGoalAsync(owner.AskAsync, Ct))).Message;
        string nothing = (await Assert.ThrowsAsync<Ag1Exception>(() => session.ResolveBudgetAsync(owner.AskAsync, Ct))).Message;

        Assert.Equal(ErrorCodes.GoalPhaseInvalid.Value, none);
        Assert.Contains("cannot resume: it paused at a limit of its budget; add more to it, or continue without limit", spent, StringComparison.Ordinal);
        Assert.Contains("has no unresolved reservation to review", nothing, StringComparison.Ordinal);
        Assert.Empty(owner.Asked);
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
