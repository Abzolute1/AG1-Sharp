using Ag1.Contracts.Events;
using Ag1.Contracts.Ipc;
using Ag1.Domain.Errors;
using Ag1.Domain.Ids;
using Ag1.Host.Tests.Support;
using Ag1.Testing.Models;

namespace Ag1.Host.Tests.Ipc;

/// <summary>
/// <c>goal.read</c> and the goal's budgets on <c>goal.start</c> (plan revisions 165 and 171, rows D-P8-87 and D-P8-93), through the real
/// Host: a session without a goal reads none and an unknown one is refused; budgets chosen at the start are the goal's, and ones beyond
/// the maximum start nothing; the read gives what the goal spent, its turns and how the last ended, each pinned check's latest result
/// and whether a later change made it stale, and a cancelled goal's end; the session list gives the latest goal's phase.
/// </summary>
public sealed class GoalReadTests
{
    private const string VerifyFile = """{"verifiers":[{"id":"lint","test":{"program":"lint.exe","arguments":["--all"]}}]}""";

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static async Task<IReadOnlyList<SessionInfoBody>> ListAsync(TestClient client) =>
        (await client.CallAsync<SessionListRequestBody, SessionListBody>(UiMethods.SessionList, new SessionListRequestBody())).Sessions;

    [Fact]
    public async Task A_session_without_a_goal_reads_none_and_an_unknown_session_is_refused()
    {
        await using HostBench bench = await HostBench.StartAsync();
        TestClient automation = await bench.ConnectAsync(IpcProtocol.AutomationRole);
        WorkspaceInfoBody workspace = await (await bench.ConnectAsync()).GrantAsync(bench.NewDirectory());
        SessionInfoBody session = await automation.CreateSessionAsync(workspace.WorkspaceId, HostBench.Script(ModelScript.Say("Hello.")));

        GoalStatusBody none = await automation.CallAsync<GoalReadBody, GoalStatusBody>(UiMethods.GoalRead, new GoalReadBody(session.SessionId));
        HostCallException unknown = await Assert.ThrowsAsync<HostCallException>(() => automation.CallAsync<GoalReadBody, GoalStatusBody>(UiMethods.GoalRead, new GoalReadBody(SessionId.New(new Ag1.Testing.SequentialIdSource()))));

        Assert.Null(none.Goal);
        Assert.Equal(ErrorCodes.EntityNotFound.Value, unknown.Code);
    }

    [Fact]
    public async Task Chosen_budgets_are_the_goals_its_turns_are_counted_and_a_limit_below_one_starts_nothing()
    {
        await using HostBench bench = await HostBench.StartAsync();
        TestClient owner = await bench.ConnectAsync();
        WorkspaceInfoBody workspace = await owner.GrantAsync(bench.NewDirectory());
        SessionInfoBody session = await owner.CreateSessionAsync(workspace.WorkspaceId, HostBench.Script(ModelScript.Say("Working on it.")));
        var chosen = new GoalBudgetBody(6_000_000, 36_000_000, 1_500, 900);

        string beyond = (await Assert.ThrowsAsync<HostCallException>(() => owner.CallAsync<GoalStartBody, TurnResultBody>(UiMethods.GoalStart, new GoalStartBody(session.SessionId, "Tidy the notes", Budgets: chosen with { ModelRequests = 0 })))).Code;
        Assert.Empty((await bench.EventsAsync()).OfType<GoalStarted>());

        // The model answers once and has nothing more; the harness's next turn finds no scripted answer and fails.
        TurnResultBody last = await owner.CallAsync<GoalStartBody, TurnResultBody>(UiMethods.GoalStart, new GoalStartBody(session.SessionId, "Tidy the notes", ["the notes are tidy"], Budgets: chosen));
        GoalStateBody goal = (await owner.CallAsync<GoalReadBody, GoalStatusBody>(UiMethods.GoalRead, new GoalReadBody(session.SessionId))).Goal!;

        Assert.Equal(ErrorCodes.TextMalformed.Value, beyond);
        Assert.Equal(TurnOutcome.Failed, last.Outcome);
        Assert.Equal(new GoalBudgets(6_000_000, 36_000_000, 1_500, 900), Assert.Single((await bench.EventsAsync()).OfType<GoalStarted>()).Budgets);
        Assert.Equal(("Tidy the notes", GoalModes.Direct, "executing", chosen), (goal.Objective, goal.Mode, goal.Phase, goal.Limits));
        Assert.Equal(["the notes are tidy"], goal.Criteria);
        Assert.Equal((2, "failed", false), (goal.Turns, goal.LastTurn, goal.TurnOpen));
        Assert.InRange(goal.Spent.ModelRequests ?? 0, 1, 2);
        Assert.True(goal.Spent.Tokens > 0);
        Assert.Empty(goal.Verifiers);
        Assert.Null(goal.EndedUtc);
        Assert.Equal("executing", (await ListAsync(owner)).Single(listed => listed.SessionId == session.SessionId).Goal);
    }

    [Fact]
    public async Task A_pinned_checks_latest_result_is_read_and_a_change_after_it_makes_it_stale()
    {
        await using HostBench bench = await HostBench.StartAsync();
        TestClient owner = (await bench.ConnectAsync()).ApproveEverything();
        string root = bench.NewDirectory();
        WorkspaceInfoBody workspace = await owner.GrantAsync(root);
        Directory.CreateDirectory(Path.Combine(root, ".ag1s"));
        await File.WriteAllTextAsync(Path.Combine(root, ".ag1s", "verify.json"), VerifyFile, Ct);
        string toolchain = bench.NewDirectory("toolchain");
        File.Copy(Path.Combine(Environment.SystemDirectory, "whoami.exe"), Path.Combine(toolchain, "lint.exe"));
        await bench.Grants.GrantToolchainAsync(workspace.WorkspaceId, toolchain, Ct);
        SessionInfoBody session = await owner.CreateSessionAsync(workspace.WorkspaceId, HostBench.Script(
            ModelScript.Call(("c1", "check", """{"kind":"test","verifier":"lint"}""")),
            ModelScript.Say("Checked."),
            ModelScript.Call(("c2", "write", """{"path":"notes.md","content":"tidy","expectedSha256":"absent"}""")),
            ModelScript.Say("Wrote.")));

        await owner.CallAsync<GoalStartBody, TurnResultBody>(UiMethods.GoalStart, new GoalStartBody(session.SessionId, "Lint clean"));
        GoalStateBody goal = (await owner.CallAsync<GoalReadBody, GoalStatusBody>(UiMethods.GoalRead, new GoalReadBody(session.SessionId))).Goal!;

        VerificationRecorded receipt = Assert.Single((await bench.EventsAsync()).OfType<VerificationRecorded>());
        GoalVerifierBody lint = Assert.Single(goal.Verifiers, static verifier => string.Equals(verifier.Id, "lint.test", StringComparison.Ordinal));
        Assert.Equal(("test", char.ToLowerInvariant(receipt.Status.ToString()[0]) + receipt.Status.ToString()[1..], true), (lint.Kind, lint.Status, lint.Stale));
        Assert.NotNull(lint.AtUtc);
        Assert.True(goal.Turns >= 2);
    }

    [Fact]
    public async Task A_cancelled_goal_reads_with_its_end_and_reason_and_the_list_says_so()
    {
        await using HostBench bench = await HostBench.StartAsync();
        TestClient owner = await bench.ConnectAsync();
        WorkspaceInfoBody workspace = await owner.GrantAsync(bench.NewDirectory());
        SessionInfoBody session = await owner.CreateSessionAsync(workspace.WorkspaceId, HostBench.Script(ModelScript.Say("Planning."), ModelScript.Say("Planning."), ModelScript.Say("Planning.")));
        await owner.CallAsync<GoalStartBody, TurnResultBody>(UiMethods.GoalStart, new GoalStartBody(session.SessionId, "Tidy the notes", Mode: GoalModes.PlanFirst));

        await owner.CallAsync<GoalCancelBody, EmptyBody>(UiMethods.GoalCancel, new GoalCancelBody(session.SessionId, "not now"));
        GoalStateBody goal = (await owner.CallAsync<GoalReadBody, GoalStatusBody>(UiMethods.GoalRead, new GoalReadBody(session.SessionId))).Goal!;

        // A goal that drafts its plan is carried on (2026-12-10): three turns that only answered, then it waits.
        Assert.Equal(("abandoned", GoalModes.PlanFirst, "not now", false, 3), (goal.Phase, goal.Mode, goal.EndReason, goal.ClockRunning, goal.Turns));
        Assert.NotNull(goal.EndedUtc);
        Assert.Equal(("abandoned", "endTurn"), ((await ListAsync(owner)).Single(listed => listed.SessionId == session.SessionId).Goal, goal.LastTurn));
    }
}
