using System.Globalization;
using Ag1.Contracts.Events;
using Ag1.Contracts.Model;
using Ag1.Domain.Errors;
using Ag1.Kernel.Goals;
using Ag1.Kernel.Sessions;
using Ag1.Kernel.Tests.Support;
using Ag1.Kernel.Turns;
using Ag1.Testing.Models;
using static Ag1.Kernel.Tests.Support.CheckBench;

namespace Ag1.Kernel.Tests.Goals;

/// <summary>
/// A goal carried from turn to turn without the owner (plan revision 171, row D-P8-93): a turn cut at the requests one turn may make,
/// or ended by the model without <c>complete</c>, is followed by the harness's turn, until the goal's budget, a stall, the owner's
/// cancel or a model with nothing more to do ends it; a turn cut at its request limit counts toward a stall as one that ended.
/// </summary>
public sealed class GoalDriverTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    /// <summary>A look that changes nothing, each one of its own so the repetition guard never sees two alike.</summary>
    private static IReadOnlyList<ModelEvent> Look(int number) => Call("ls", "{\"path\":\"look" + number.ToString(CultureInfo.InvariantCulture) + "\"}");

    private static Func<IReadOnlyList<ModelRequest>, IReadOnlyList<ModelEvent>>[] Looks(int count) =>
        [.. Enumerable.Range(1, count).Select(static number => (Func<IReadOnlyList<ModelRequest>, IReadOnlyList<ModelEvent>>)(_ => Look(number)))];

    /// <summary>A session whose goals the harness carries on; with no <paramref name="maxRequestsPerTurn"/>, as the Host gives, a goal's turn is cut at <see cref="KernelOptions.GoalRequestsPerTurn"/>.</summary>
    private static async Task<(KernelBench Bench, SessionActor Session)> StartAsync(ReactiveModel model, int? maxRequestsPerTurn = null)
    {
        KernelBench bench = await KernelBench.CreateAsync();
        bench.Options = bench.Options with { ContinueGoals = true, MaxRequestsPerTurn = maxRequestsPerTurn };
        await AutonomousAsync(bench, model, "dotnet.exe");
        return (bench, await bench.StartSessionAsync());
    }

    private static string Said(ModelRequest request) => request.Messages.OfType<UserMessage>().Last().Text;

    private sealed class SwitchableConfiguration(KernelOptions options) : ISessionConfiguration
    {
        public bool Refuse { get; set; }

        public ValueTask<KernelOptions> OptionsAsync(Domain.Ids.SessionId session, CancellationToken cancellationToken) =>
            Refuse ? throw new Ag1Exception(ErrorCodes.GoalPhaseInvalid, "The requested model is unavailable.") : ValueTask.FromResult(options);
    }

    [Fact]
    public async Task A_refused_automatic_turn_preserves_the_error_and_records_a_resumable_pause()
    {
        await using KernelBench bench = await KernelBench.CreateAsync();
        bench.Options = bench.Options with { ContinueGoals = true };
        var settings = new SwitchableConfiguration(bench.Options);
        bench.Configuration = settings;
        var model = new ReactiveModel(_ =>
        {
            settings.Refuse = true;
            return ModelScript.Say("Still working.");
        });
        await AutonomousAsync(bench, model, "dotnet.exe");
        SessionActor session = await bench.StartSessionAsync();
        Ag1Exception error = await Assert.ThrowsAsync<Ag1Exception>(() => session.StartGoalAsync(new GoalSpec("Check it", [], GoalMode.Direct), Ct));
        Assert.Equal("The requested model is unavailable.", error.Message);
        var events = await bench.EventsAsync(session.SessionId);
        Assert.True(Assert.Single(events.OfType<GoalPaused>()).ContinuationRefused);
        Assert.Single(events.OfType<TurnEnded>());
        Assert.True(bench.Journal.Verify().IsValid);
        settings.Refuse = false;
        await bench.CrashAndRestartAsync();
        SessionActor reopened = await bench.OpenSessionAsync(session.SessionId);
        await reopened.ResumeAsync(Ct);
        Ag1Exception paused = await Assert.ThrowsAsync<Ag1Exception>(() => reopened.PromptAsync("More.", Ct));
        Assert.Contains("the next automatic turn could not start", paused.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_goal_whose_model_never_completes_runs_past_one_turn_until_its_request_budget_stalls_it()
    {
        var model = new ReactiveModel(Looks(200));
        (KernelBench bench, SessionActor session) = await StartAsync(model);
        await using KernelBench owned = bench;

        TurnResult last = await session.StartGoalAsync(new GoalSpec("Keep looking", [], GoalMode.Direct, Budgets: GoalSpec.DefaultBudgets with { ModelRequests = 60 }), Ct);

        IReadOnlyList<EventPayload> events = await bench.EventsAsync(session.SessionId);
        GoalStarted goal = Assert.Single(events.OfType<GoalStarted>());
        Assert.Equal(new GoalStalled(goal.GoalId, StallReason.BudgetExhausted), Assert.Single(events.OfType<GoalStalled>()));
        Assert.Equal([TurnOutcome.RequestLimit, TurnOutcome.Failed], events.OfType<TurnEnded>().Select(static ended => ended.Outcome));
        Assert.Equal(60, events.OfType<TurnModelRequested>().Count());
        Assert.Equal((TurnOutcome.Failed, ErrorCodes.GoalStalled), (last.Outcome, last.Error));

        // The goal's first turn was cut at the requests a goal's turn makes (row D-P8-122), though the session sets no cap of its own.
        Assert.Equal(KernelOptions.GoalRequestsPerTurn, events.OfType<TurnModelRequested>().Count(requested => requested.TurnId == events.OfType<TurnStarted>().First().TurnId));

        // The second turn was the harness's, in its own words, with what is left of the budget.
        Assert.StartsWith(GoalDriver.Marker, Said(model.Requests[50]), StringComparison.Ordinal);
        Assert.Contains("Budget left: 10 model requests", Said(model.Requests[50]), StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_model_that_ends_its_answer_early_is_continued_and_one_with_nothing_more_to_do_is_left_after_three_bare_answers()
    {
        var model = new ReactiveModel(_ => Look(1), _ => ModelScript.Say("Stopping here."), _ => Look(2), _ => ModelScript.Say("Done, I think."));
        (KernelBench bench, SessionActor session) = await StartAsync(model);
        await using KernelBench owned = bench;

        TurnResult last = await session.StartGoalAsync(new GoalSpec("Tidy the notes", ["the notes are tidy"], GoalMode.Direct), Ct);

        IReadOnlyList<EventPayload> events = await bench.EventsAsync(session.SessionId);
        // Two turns that worked, then three that only answered: the third bare answer in a row ends the continuation.
        Assert.Equal(5, events.OfType<TurnEnded>().Count());

        // Whose turn each is, in the journal's own words: the owner's first, then the goal's second to fifth, started by the harness.
        Assert.Equal([null, 2, 3, 4, 5], events.OfType<TurnStarted>().Select(static started => started.GoalTurn));
        Assert.All(events.OfType<TurnEnded>(), static ended => Assert.Equal(TurnOutcome.EndTurn, ended.Outcome));
        Assert.Equal(TurnOutcome.EndTurn, last.Outcome);
        Assert.Empty(events.OfType<GoalStalled>());
        string continued = Said(model.Requests[2]);
        Assert.StartsWith(GoalDriver.Marker, continued, StringComparison.Ordinal);
        Assert.Contains("- the notes are tidy", continued, StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_goal_that_makes_no_progress_stalls_on_its_third_turn_and_nothing_follows_it()
    {
        var model = new ReactiveModel(_ => Look(1), _ => ModelScript.Say("One."), _ => Look(2), _ => ModelScript.Say("Two."), _ => Look(3), _ => ModelScript.Say("Three."), _ => Look(4), _ => ModelScript.Say("Four."));
        (KernelBench bench, SessionActor session) = await StartAsync(model);
        await using KernelBench owned = bench;

        await session.StartGoalAsync(new GoalSpec("Ship it", [], GoalMode.Direct), Ct);

        IReadOnlyList<EventPayload> events = await bench.EventsAsync(session.SessionId);
        Assert.Equal(new GoalStalled(Assert.Single(events.OfType<GoalStarted>()).GoalId, StallReason.NoProgress), Assert.Single(events.OfType<GoalStalled>()));
        Assert.Equal(3, events.OfType<TurnEnded>().Count());
        Assert.Equal(6, model.Requests.Count);
    }

    [Fact]
    public async Task Turns_cut_at_their_request_limit_count_toward_a_stall_so_a_cut_never_hides_one()
    {
        var model = new ReactiveModel(Looks(40));
        (KernelBench bench, SessionActor session) = await StartAsync(model, maxRequestsPerTurn: 3);
        await using KernelBench owned = bench;

        await session.StartGoalAsync(new GoalSpec("Keep looking", [], GoalMode.Direct), Ct);

        IReadOnlyList<EventPayload> events = await bench.EventsAsync(session.SessionId);
        Assert.Equal(StallReason.NoProgress, Assert.Single(events.OfType<GoalStalled>()).Reason);
        Assert.Equal([TurnOutcome.RequestLimit, TurnOutcome.RequestLimit, TurnOutcome.RequestLimit], events.OfType<TurnEnded>().Select(static ended => ended.Outcome));
        Assert.All(events.OfType<TurnEnded>(), static ended => Assert.NotNull(ended.Progress));
    }

    [Fact]
    public async Task The_owners_cancel_stops_the_running_turn_and_no_turn_follows_it()
    {
        SessionActor? running = null;
        Task? cancelled = null;
        var model = new ReactiveModel(
            _ => Look(1),
            _ => ModelScript.Say("Stopping here."),
            _ =>
            {
                cancelled = running!.CancelGoalAsync("enough", Ct);
                return Look(2);
            });
        (KernelBench bench, SessionActor session) = await StartAsync(model);
        await using KernelBench owned = bench;
        running = session;

        TurnResult last = await session.StartGoalAsync(new GoalSpec("Tidy the notes", [], GoalMode.Direct), Ct);
        await cancelled!;

        IReadOnlyList<EventPayload> events = await bench.EventsAsync(session.SessionId);
        Assert.Equal(TurnOutcome.Cancelled, last.Outcome);
        Assert.Equal([TurnOutcome.EndTurn, TurnOutcome.Cancelled], events.OfType<TurnEnded>().Select(static ended => ended.Outcome));
        Assert.Equal("enough", Assert.Single(events.OfType<GoalAbandoned>()).Reason);
        Assert.Equal(3, model.Requests.Count);
    }

    [Fact]
    public async Task Without_continuing_switched_on_a_goals_next_turn_stays_the_owners()
    {
        var model = new ReactiveModel(_ => Look(1), _ => ModelScript.Say("Stopping here."));
        await using KernelBench bench = await KernelBench.CreateAsync();
        await AutonomousAsync(bench, model, "dotnet.exe");
        SessionActor session = await bench.StartSessionAsync();

        await session.StartGoalAsync(new GoalSpec("Tidy the notes", [], GoalMode.Direct), Ct);

        Assert.Single((await bench.EventsAsync(session.SessionId)).OfType<TurnEnded>());
        Assert.Equal(2, model.Requests.Count);
    }
}
