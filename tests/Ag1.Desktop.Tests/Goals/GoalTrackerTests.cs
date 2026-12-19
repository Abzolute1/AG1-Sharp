using Ag1.Contracts.Ipc;
using Ag1.Desktop.Presentation.Goals;
using Ag1.Desktop.Presentation.Shell;
using Ag1.Desktop.Tests.Support;
using Ag1.Domain.Ids;
using Ag1.Host.Tests.Support;
using Ag1.Testing.Models;

namespace Ag1.Desktop.Tests.Goals;

/// <summary>
/// The goal tracker of the session panel (plan revisions 165 and 171, rows D-P8-87 and D-P8-93): every state in plain words, the
/// budgets as figures with their share spent, the checks with their latest result, and, against a real Host, a goal started from the
/// composer's choice shown with its budget, the turn it is on and why it waits, then cancelled to its end.
/// </summary>
public sealed class GoalTrackerTests
{
    private const int TestTimeoutMs = 120_000;

    private static readonly DateTimeOffset Started = new(2026, 12, 4, 20, 0, 0, TimeSpan.Zero);

    private static GoalStateBody State(string phase, bool turnOpen = false, string? stall = null, string? lastTurn = null) => new(
        "Ship the parser",
        ["the tests pass"],
        GoalModes.Direct,
        phase,
        GoalPreset.Overnight.Budgets,
        new GoalBudgetBody(5_000_000, 4_320_000, 1_250, 300),
        ClockRunning: false,
        turnOpen,
        [new GoalVerifierBody("dotnet.test", "test", "passed", Started, Stale: true), new GoalVerifierBody("dotnet.build", "build", "notRun")],
        Started,
        stall,
        Turns: 4,
        LastTurn: lastTurn);

    [Theory]
    [InlineData("planning", false, null, null, "Planning")]
    [InlineData("planSubmitted", false, null, null, "Plan ready for your review")]
    [InlineData("executing", true, null, null, "Working")]
    [InlineData("verifying", true, null, null, "Checking")]
    [InlineData("committing", true, null, null, "Finishing")]
    [InlineData("executing", false, null, "failed", "Waiting for you")]
    [InlineData("reviewRequired", false, null, null, "Waiting for your review")]
    [InlineData("stalled", false, "noProgress", null, "Stalled")]
    [InlineData("stalled", false, "repetition", null, "Stalled")]
    [InlineData("stalled", false, "usageUnresolved", null, "Stalled")]
    [InlineData("stalled", false, "budgetExhausted", null, "Paused at its limit")]
    [InlineData("stalled", false, "paused", null, "Paused")]
    [InlineData("completed", false, null, null, "Done")]
    [InlineData("abandoned", false, null, null, "Cancelled")]
    public void Every_state_has_its_name_and_one_plain_sentence_with_no_code_of_the_Hosts(string phase, bool turnOpen, string? stall, string? lastTurn, string title)
    {
        (string shown, string line) = GoalWords.State(State(phase, turnOpen, stall, lastTurn));

        Assert.Equal(title, shown);
        Assert.EndsWith(".", line, StringComparison.Ordinal);
        Assert.DoesNotMatch("[a-z][A-Z]", line);
        Assert.DoesNotContain("AG1-", line, StringComparison.Ordinal);
    }

    [Fact]
    public void A_goal_paused_at_its_limit_names_the_limit_it_reached_and_a_waiting_goal_says_why_from_its_last_turn()
    {
        // Row D-P8-115: a limit reached pauses the goal; it is never "out of budget", and a budget without a limit is never the one named.
        GoalStateBody spent = State("stalled", stall: "budgetExhausted") with { Spent = new GoalBudgetBody(1_000, 1_000, 10, 3_000) };
        GoalStateBody tools = spent with { Limits = new GoalBudgetBody(ToolCalls: 10), Spent = new GoalBudgetBody(9_000_000, 90_000_000, 10, 4_000) };

        Assert.Equal("It reached its request limit. Add more, or continue without limit; what it did stays.", GoalWords.State(spent).Line);
        Assert.Equal("request", GoalWords.SpentBudget(spent));
        Assert.Equal("tool call", GoalWords.SpentBudget(tools));
        Assert.Equal(("Paused", "The next automatic turn could not start. Check the error, then resume the goal."), GoalWords.State(State("stalled", stall: "continuationRefused")));
        Assert.Equal(("Paused", "You paused it. Nothing runs until you resume it."), GoalWords.State(State("stalled", stall: "paused")));
        Assert.True(GoalWords.AtLimit(spent));
        Assert.False(GoalWords.AtLimit(State("stalled", stall: "paused")));
        Assert.True(GoalWords.Paused(State("stalled", stall: "paused")));
        Assert.StartsWith("Its last turn failed.", GoalWords.Waiting("failed"), StringComparison.Ordinal);
        Assert.StartsWith("The background service stopped", GoalWords.Waiting("interrupted"), StringComparison.Ordinal);
        Assert.StartsWith("The model answered three times", GoalWords.Waiting("endTurn"), StringComparison.Ordinal);
        Assert.StartsWith("The model stopped before", GoalWords.Waiting(null), StringComparison.Ordinal);
    }

    [Fact]
    public void The_budgets_are_figures_of_what_is_spent_of_what_is_allowed_with_their_share()
    {
        IReadOnlyList<GoalMeter> meters = GoalTracker.MetersOf(State("executing", turnOpen: true), 4_320_000);

        Assert.Equal(["Time", "Requests", "Tool calls", "Tokens"], meters.Select(static meter => meter.Name), StringComparer.Ordinal);
        Assert.Equal("1 h 12 min of 16 h", meters[0].Figure);
        Assert.Equal(0.075, meters[0].Fill, 6);
        Assert.Equal(0.1, meters[1].Fill, 6);
        Assert.Equal(0.25, meters[2].Fill, 6);
        Assert.Equal(0.25, meters[3].Fill, 6);
        Assert.Equal("5M of 20M", meters[3].Figure);
        Assert.Equal("details.goal.budget.requests", meters[1].AutomationId);
        Assert.EndsWith("10 percent used", meters[1].AccessibleName, StringComparison.Ordinal);
        Assert.Equal(1.0, GoalWords.Share(9, 3), 6);
        Assert.Equal(0.0, GoalWords.Share(9, 0), 6);
        Assert.Equal(("under a minute", "12 min", "16 h"), (GoalWords.Duration(59_000), GoalWords.Duration(720_000), GoalWords.Duration(57_600_000)));
    }

    [Fact]
    public void A_budget_without_a_limit_shows_what_is_spent_as_a_plain_figure_with_no_bar()
    {
        GoalStateBody unlimited = State("executing", turnOpen: true) with { Limits = new GoalBudgetBody(ToolCalls: 500), Spent = new GoalBudgetBody(1_200_000, 3_120_000, 41, 12) };

        IReadOnlyList<GoalMeter> meters = GoalTracker.MetersOf(unlimited, 3_120_000);

        Assert.Equal(["52 min", "12", "41 of 500", "1.2M tokens"], meters.Select(static meter => meter.Figure), StringComparer.Ordinal);
        Assert.Equal([false, false, true, false], meters.Select(static meter => meter.Limited));
        Assert.Equal([0.0, 0.0, 0.082, 0.0], meters.Select(static meter => Math.Round(meter.Fill, 3)));
        Assert.Equal("Tokens: 1.2M tokens so far, no limit", meters[3].AccessibleName);
        Assert.Equal("No limit", GoalWords.BudgetName(new GoalBudgetBody()));

        // Add more offers as much again of each limit; a budget without one stays without one.
        Assert.Equal(new GoalBudgetBody(4_000_000, null, 1_000, 600), GoalTracker.More(new GoalBudgetBody(2_000_000, null, 500, 300)));
        Assert.Equal(new GoalBudgetBody(long.MaxValue - 1, null, int.MaxValue - 1, null), GoalTracker.More(new GoalBudgetBody(long.MaxValue - 5, null, int.MaxValue - 5, null)));
    }

    [Fact(Timeout = TestTimeoutMs)]
    public async Task A_working_goal_offers_pause_a_paused_one_resume_and_one_paused_at_its_limit_add_more_and_continue_without_limit()
    {
        await using HostBench bench = await HostBench.StartAsync();
        TestClient owner = await bench.ConnectAsync();
        WorkspaceInfoBody workspace = await owner.GrantAsync(bench.NewDirectory());
        // The first session's goal answers three times and waits, working; the second's reaches its one tool call.
        SessionInfoBody working = await owner.CreateSessionAsync(workspace.WorkspaceId, HostBench.Script(ModelScript.Say("One."), ModelScript.Say("Two."), ModelScript.Say("Three.")));
        SessionInfoBody limited = await owner.CreateSessionAsync(workspace.WorkspaceId, HostBench.Script(ModelScript.Call(("l1", "ls", """{"path":"look1"}""")), ModelScript.Say("Never asked.")));
        await owner.CallAsync<GoalStartBody, TurnResultBody>(UiMethods.GoalStart, new GoalStartBody(working.SessionId, "Tidy the notes", Budgets: new GoalBudgetBody()));
        await owner.CallAsync<GoalStartBody, TurnResultBody>(UiMethods.GoalStart, new GoalStartBody(limited.SessionId, "Tidy the notes", Budgets: new GoalBudgetBody(ToolCalls: 1)));
        var ui = new InlineUi();
        await using var shell = new ShellViewModel(new BenchConnector(bench.Options.PipeName), ui, "test-desktop");
        await shell.ConnectAsync(startHost: false, TestContext.Current.CancellationToken);
        await InlineUi.UntilAsync(shell, static view => view.Sessions.Count > 1, TestContext.Current.CancellationToken);

        // Working, with no limit: plain figures, and Pause.
        shell.SelectedSession = shell.Sessions.Single(row => string.Equals(row.SessionId, TypedId.Format(working.SessionId), StringComparison.Ordinal));
        GoalTracker tracker = shell.TaskPane!.Goal;
        await InlineUi.UntilAsync(tracker, () => ui.Read(() => tracker.HasGoal), TestContext.Current.CancellationToken);
        Assert.Equal((true, false, false), ui.Read(() => (tracker.CanPause, tracker.CanResume, tracker.CanRaise)));
        Assert.DoesNotContain(ui.Read(() => tracker.Meters.ToArray()), static meter => meter.Figure.Contains(" of ", StringComparison.Ordinal) || meter.Limited);
        Assert.StartsWith("No limit · started ", ui.Read(() => tracker.BudgetLine), StringComparison.Ordinal);

        await tracker.PauseAsync(TestContext.Current.CancellationToken);
        await InlineUi.UntilAsync(tracker, () => ui.Read(() => string.Equals(tracker.StateTitle, "Paused", StringComparison.Ordinal)), TestContext.Current.CancellationToken);
        Assert.Equal((false, true, false, true), ui.Read(() => (tracker.CanPause, tracker.CanResume, tracker.CanRaise, tracker.CanCancel)));
        Assert.Equal("You paused it. Nothing runs until you resume it.", ui.Read(() => tracker.StateLine));
        await InlineUi.UntilAsync(shell, view => view.Sessions.Single(row => string.Equals(row.SessionId, TypedId.Format(working.SessionId), StringComparison.Ordinal)).Run is "paused", TestContext.Current.CancellationToken);
        Assert.Equal("Goal paused", ui.Read(() => shell.Sessions.Single(row => string.Equals(row.SessionId, TypedId.Format(working.SessionId), StringComparison.Ordinal)).StateWords));

        // Paused at its limit: the state says which, and the way on is more, or no limit.
        shell.SelectedSession = shell.Sessions.Single(row => string.Equals(row.SessionId, TypedId.Format(limited.SessionId), StringComparison.Ordinal));
        tracker = shell.TaskPane!.Goal;
        await InlineUi.UntilAsync(tracker, () => ui.Read(() => string.Equals(tracker.StateTitle, "Paused at its limit", StringComparison.Ordinal)), TestContext.Current.CancellationToken);
        Assert.Equal((false, false, true, true), ui.Read(() => (tracker.CanPause, tracker.CanResume, tracker.CanRaise, tracker.CanCancel)));
        Assert.StartsWith("It reached its tool call limit.", ui.Read(() => tracker.StateLine), StringComparison.Ordinal);
        Assert.Equal("1 of 1", ui.Read(() => tracker.Meters[2].Figure));
        Assert.Equal("Goal paused at its limit", ui.Read(() => shell.Sessions.Single(row => string.Equals(row.SessionId, TypedId.Format(limited.SessionId), StringComparison.Ordinal)).StateWords));
    }

    [Fact(Timeout = TestTimeoutMs)]
    public async Task A_goal_with_a_50000_character_objective_starts_from_the_composer_and_the_tracker_holds_all_of_it_at_once()
    {
        // Row D-P8-119: the composer's choice and the Host take a whole specification; goal.read gives it back whole, and showing it is cheap.
        string objective = string.Concat(Enumerable.Repeat("The parser reads one more kind of input and says where it fails. ", 800))[..50_000];
        await using HostBench bench = await HostBench.StartAsync();
        TestClient owner = await bench.ConnectAsync();
        WorkspaceInfoBody workspace = await owner.GrantAsync(bench.NewDirectory());
        SessionInfoBody session = await owner.CreateSessionAsync(workspace.WorkspaceId, HostBench.Script(ModelScript.Say("On it.")));
        var ui = new InlineUi();
        await using var shell = new ShellViewModel(new BenchConnector(bench.Options.PipeName), ui, "test-desktop");
        await shell.ConnectAsync(startHost: false, TestContext.Current.CancellationToken);
        await InlineUi.UntilAsync(shell, static view => view.Sessions.Count > 0, TestContext.Current.CancellationToken);
        shell.SelectedSession = shell.Sessions.Single(row => string.Equals(row.SessionId, TypedId.Format(session.SessionId), StringComparison.Ordinal));
        GoalTracker tracker = shell.TaskPane!.Goal;
        GoalChoice choice = GoalChoice.Default with { Criteria = new string('c', 1_000) };
        Assert.Null(choice.Problem);

        await owner.CallAsync<GoalStartBody, TurnResultBody>(UiMethods.GoalStart, new GoalRequest(choice.CriteriaList, choice.Budgets).Body(session.SessionId, objective));
        await InlineUi.UntilAsync(tracker, () => ui.Read(() => tracker.Objective.Length == objective.Length), TestContext.Current.CancellationToken);

        Assert.Equal(objective, ui.Read(() => tracker.Objective));
        Assert.Equal([new string('c', 1_000)], ui.Read(() => tracker.Criteria.ToArray()));
        GoalStateBody state = ui.Read(() => tracker.Goal!);
        long start = TimeProvider.System.GetTimestamp();
        for (int again = 0; again < 100; again++)
        {
            _ = ui.Read(() =>
            {
                tracker.Show(state);
                return again;
            });
        }

        TimeSpan took = TimeProvider.System.GetElapsedTime(start);
        Assert.True(took < TimeSpan.FromSeconds(2), $"Showing a 50,000-character objective 100 times took {took.TotalMilliseconds} ms.");
    }

    [Fact]
    public void A_check_says_its_latest_result_in_words_and_a_pass_before_a_change_is_out_of_date()
    {
        Assert.Equal("Passed, out of date", GoalWords.Check(new GoalVerifierBody("dotnet.test", "test", "passed", Started, Stale: true)));
        Assert.Equal("Passed", GoalWords.Check(new GoalVerifierBody("dotnet.test", "test", "passed", Started)));
        Assert.Equal("Failed", GoalWords.Check(new GoalVerifierBody("dotnet.test", "test", "failed", Started)));
        Assert.Equal("Not run yet", GoalWords.Check(new GoalVerifierBody("dotnet.test", "test", "notRun", Stale: true)));
        Assert.Equal("Ran out of time", GoalWords.Check(new GoalVerifierBody("dotnet.test", "test", "timedOut", Started)));
        Assert.Equal(("Overnight budget", "Custom budget"), (GoalWords.BudgetName(GoalPreset.Overnight.Budgets), GoalWords.BudgetName(GoalPreset.Defaults with { Tokens = 7 })));
    }

    [Fact(Timeout = TestTimeoutMs)]
    public async Task A_goal_started_with_a_chosen_budget_is_tracked_with_its_turn_and_why_it_waits_and_a_cancel_ends_it()
    {
        await using HostBench bench = await HostBench.StartAsync();
        TestClient owner = await bench.ConnectAsync();
        WorkspaceInfoBody workspace = await owner.GrantAsync(bench.NewDirectory());
        SessionInfoBody session = await owner.CreateSessionAsync(workspace.WorkspaceId, HostBench.Script(ModelScript.Say("Working on it.")));
        var ui = new InlineUi();
        await using var shell = new ShellViewModel(new BenchConnector(bench.Options.PipeName), ui, "test-desktop");
        await shell.ConnectAsync(startHost: false, TestContext.Current.CancellationToken);
        await InlineUi.UntilAsync(shell, static view => view.Sessions.Count > 0, TestContext.Current.CancellationToken);
        shell.SelectedSession = shell.Sessions.Single(row => string.Equals(row.SessionId, TypedId.Format(session.SessionId), StringComparison.Ordinal));
        GoalTracker tracker = shell.TaskPane!.Goal;

        // The composer's choice: a long budget and one criterion. The model answers once and has nothing more; the harness's
        // next turn finds no answer from the scripted model, fails, and the goal waits for the owner.
        GoalChoice choice = GoalChoice.Default with { Criteria = "the notes are tidy", Preset = "long" };
        await owner.CallAsync<GoalStartBody, TurnResultBody>(UiMethods.GoalStart, new GoalRequest(choice.CriteriaList, choice.Budgets).Body(session.SessionId, "Tidy the notes"));
        await InlineUi.UntilAsync(tracker, () => ui.Read(() => string.Equals(tracker.StateTitle, "Waiting for you", StringComparison.Ordinal)), TestContext.Current.CancellationToken);

        Assert.Equal(("Tidy the notes", true, true), ui.Read(() => (tracker.Objective, tracker.IsLive, tracker.CanKeepGoing)));
        Assert.Equal(["the notes are tidy"], ui.Read(() => tracker.Criteria.ToArray()));
        Assert.StartsWith("Its last turn failed.", ui.Read(() => tracker.StateLine), StringComparison.Ordinal);
        Assert.StartsWith("Long budget · started ", ui.Read(() => tracker.BudgetLine), StringComparison.Ordinal);
        Assert.EndsWith(" · turn 2", ui.Read(() => tracker.BudgetLine), StringComparison.Ordinal);
        Assert.EndsWith(" of 900", ui.Read(() => tracker.Meters[1].Figure), StringComparison.Ordinal);
        Assert.EndsWith(" of 10 h", ui.Read(() => tracker.Meters[0].Figure), StringComparison.Ordinal);
        Assert.Equal(GoalPreset.LongRun.Budgets, ui.Read(() => tracker.Goal!.Limits));
        Assert.True(ui.Read(() => tracker.CanCancel));
        Assert.False(ui.Read(() => tracker.CanResume));

        await tracker.CancelAsync(TestContext.Current.CancellationToken);
        await InlineUi.UntilAsync(tracker, () => ui.Read(() => string.Equals(tracker.StateTitle, "Cancelled", StringComparison.Ordinal)), TestContext.Current.CancellationToken);

        Assert.Equal((false, false, false, string.Empty), ui.Read(() => (tracker.IsLive, tracker.CanCancel, tracker.CanKeepGoing, tracker.Notice)));
        await InlineUi.UntilAsync(shell, view => view.Sessions.Single(row => string.Equals(row.SessionId, TypedId.Format(session.SessionId), StringComparison.Ordinal)).Facts.Goal is "abandoned", TestContext.Current.CancellationToken);
    }
}
