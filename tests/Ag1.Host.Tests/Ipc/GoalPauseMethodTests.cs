using Ag1.Contracts.Events;
using Ag1.Contracts.Ipc;
using Ag1.Domain.Authority;
using Ag1.Domain.Errors;
using Ag1.Domain.Ids;
using Ag1.Host.Tests.Support;
using Ag1.Testing.Models;

namespace Ag1.Host.Tests.Ipc;

/// <summary>
/// <c>goal.pause</c> and <c>goal.resume</c> with new limits through the Host (the owner, 2026-12-05, row D-P8-115): a goal started with
/// no limit reads so; the owner pauses it, it reads as paused in <c>goal.read</c> and <c>session.list</c> and takes no prompt; the owner
/// resumes it and the harness carries it on by itself; paused again, it stays paused across a restart; a limit reached pauses it, and it
/// resumes only with more; pausing, resuming and new limits are the owner's, and a refusal says what to do.
/// </summary>
public sealed class GoalPauseMethodTests
{
    private static IReadOnlyList<Contracts.Model.ModelEvent> Look(int number) =>
        ModelScript.Call((string.Create(System.Globalization.CultureInfo.InvariantCulture, $"l{number}"), "ls", string.Create(System.Globalization.CultureInfo.InvariantCulture, $$"""{"path":"look{{number}}"}""")));

    private static Task<GoalStatusBody> ReadAsync(TestClient client, SessionId session) =>
        client.CallAsync<GoalReadBody, GoalStatusBody>(UiMethods.GoalRead, new GoalReadBody(session));

    private static async Task<SessionInfoBody> ListedAsync(TestClient client, SessionId session) =>
        (await client.CallAsync<SessionListRequestBody, SessionListBody>(UiMethods.SessionList, new SessionListRequestBody())).Sessions.Single(listed => listed.SessionId == session);

    /// <summary>Waits until <paramref name="turns"/> turns have ended after the goal's resume, as the Host tells its subscriber, in order.</summary>
    private static Task TurnsEndedAfterResumeAsync(TestClient client, int turns)
    {
        bool resumed = false;
        int seen = 0;
        return client.WaitForAsync<JournalEventBody>(UiMethods.JournalEvent, one =>
        {
            resumed |= string.Equals(one.Type, EventTypes.GoalResumed, StringComparison.Ordinal);
            return resumed && string.Equals(one.Type, EventTypes.TurnEnded, StringComparison.Ordinal) && ++seen == turns;
        });
    }

    [Fact]
    public async Task The_owner_pauses_a_goal_without_limits_resuming_carries_it_on_and_a_restart_leaves_it_paused()
    {
        // The goal's own turn, then three bare answers leave it waiting; after the resume, a look and three bare answers again.
        string script = HostBench.Script(
            Look(1), ModelScript.Say("Stopping."), ModelScript.Say("One."), ModelScript.Say("Two."), ModelScript.Say("Three."),
            Look(2), ModelScript.Say("Back."), ModelScript.Say("Four."), ModelScript.Say("Five."), ModelScript.Say("Six."));
        await using HostBench bench = await HostBench.StartAsync();
        TestClient owner = await bench.ConnectAsync();
        await owner.SubscribeAsync();
        TestClient automation = await bench.ConnectAsync(IpcProtocol.AutomationRole);
        WorkspaceInfoBody workspace = await owner.GrantAsync(bench.NewDirectory());
        SessionInfoBody session = await owner.CreateSessionAsync(workspace.WorkspaceId, script);

        // The scripted model has no catalog price the Host knows, so the default would be Standard: the owner chooses no limit.
        await owner.CallAsync<GoalStartBody, TurnResultBody>(UiMethods.GoalStart, new GoalStartBody(session.SessionId, "Tidy the notes", Budgets: new GoalBudgetBody()));
        GoalStateBody working = (await ReadAsync(owner, session.SessionId)).Goal!;
        HostCallException byAutomation = await Assert.ThrowsAsync<HostCallException>(() => automation.CallAsync<GoalResumeBody, GoalResumeResultBody>(UiMethods.GoalPause, new GoalResumeBody(session.SessionId)));
        GoalResumeResultBody paused = await owner.CallAsync<GoalResumeBody, GoalResumeResultBody>(UiMethods.GoalPause, new GoalResumeBody(session.SessionId));
        GoalStateBody held = (await ReadAsync(owner, session.SessionId)).Goal!;
        string prompt = (await Assert.ThrowsAsync<HostCallException>(() => owner.PromptAsync(session.SessionId, "more"))).Code;
        string again = (await Assert.ThrowsAsync<HostCallException>(() => owner.CallAsync<GoalResumeBody, GoalResumeResultBody>(UiMethods.GoalPause, new GoalResumeBody(session.SessionId)))).Code;

        // No limit, and what is spent is still counted.
        Assert.Equal(("executing", new GoalBudgetBody()), (working.Phase, working.Limits));
        Assert.True(working.Spent is { ModelRequests: 5, ToolCalls: 1 }, "the spend of a goal without limits is not counted");
        Assert.Equal(GoalBudgets.Unlimited, Assert.Single((await bench.EventsAsync()).OfType<GoalStarted>()).Budgets);
        Assert.Equal(ErrorCodes.RoleNotPermitted.Value, byAutomation.Code);
        Assert.Contains("Pausing a goal, resuming it and changing its limits are the owner's", byAutomation.Message, StringComparison.Ordinal);
        Assert.Equal(("stalled", "paused", false), (held.Phase, held.StallReason, held.ClockRunning));
        Assert.Equal(SessionRunStates.Paused, (await ListedAsync(owner, session.SessionId)).Run);
        Assert.Equal((ErrorCodes.GoalPhaseInvalid.Value, ErrorCodes.GoalPhaseInvalid.Value), (prompt, again));

        // The owner resumes it: asked once, about the pause; the harness carries it on by itself until three bare answers.
        string resumedByAutomation = (await Assert.ThrowsAsync<HostCallException>(() => automation.CallAsync<GoalResumeBody, GoalResumeResultBody>(UiMethods.GoalResume, new GoalResumeBody(session.SessionId)))).Code;
        Task carried = TurnsEndedAfterResumeAsync(owner, 4);
        GoalResumeResultBody resumed = await owner.CallAsync<GoalResumeBody, GoalResumeResultBody>(UiMethods.GoalResume, new GoalResumeBody(session.SessionId));
        await carried;

        Assert.Equal(ErrorCodes.RoleNotPermitted.Value, resumedByAutomation);
        Assert.Equal(paused.GoalId, resumed.GoalId);
        ApprovalRequestedBody asked = Assert.Single(owner.ControlQuestions);
        Assert.Equal(ApprovalSubjects.GoalResume, asked.Subject);
        Assert.Equal("the user paused it", asked.Fields.Single(static field => string.Equals(field.Label, "Paused because", StringComparison.Ordinal)).Value);
        IReadOnlyList<EventPayload> events = await bench.EventsAsync();
        Assert.Equal(new GoalResumed(paused.GoalId), Assert.Single(events.OfType<GoalResumed>()));
        Assert.Equal(8, events.OfType<TurnEnded>().Count());
        Assert.Equal("executing", (await ReadAsync(owner, session.SessionId)).Goal!.Phase);

        // Paused again, a restart leaves it paused; nothing of it runs.
        await owner.CallAsync<GoalResumeBody, GoalResumeResultBody>(UiMethods.GoalPause, new GoalResumeBody(session.SessionId));
        await bench.RestartAsync();
        owner = await bench.ConnectAsync();
        GoalStateBody restarted = (await ReadAsync(owner, session.SessionId)).Goal!;
        Assert.Equal(("stalled", "paused", false), (restarted.Phase, restarted.StallReason, restarted.ClockRunning));
        Assert.Equal(SessionRunStates.Paused, (await ListedAsync(owner, session.SessionId)).Run);
        Assert.Equal(2, (await bench.EventsAsync()).OfType<GoalPaused>().Count());
        Assert.Equal(8, (await bench.EventsAsync()).OfType<TurnEnded>().Count());
    }

    [Fact]
    public async Task A_goal_paused_at_its_limit_reads_so_and_resumes_only_with_more_which_the_owner_is_asked_about()
    {
        string script = HostBench.Script(Look(1), Look(2), ModelScript.Say("Done for now."), ModelScript.Say("One."), ModelScript.Say("Two."), ModelScript.Say("Three."));
        await using HostBench bench = await HostBench.StartAsync();
        TestClient owner = await bench.ConnectAsync();
        await owner.SubscribeAsync();
        WorkspaceInfoBody workspace = await owner.GrantAsync(bench.NewDirectory());
        SessionInfoBody session = await owner.CreateSessionAsync(workspace.WorkspaceId, script);

        TurnResultBody stopped = await owner.CallAsync<GoalStartBody, TurnResultBody>(UiMethods.GoalStart, new GoalStartBody(session.SessionId, "Tidy the notes", Budgets: new GoalBudgetBody(ToolCalls: 1)));
        GoalStateBody atLimit = (await ReadAsync(owner, session.SessionId)).Goal!;
        HostCallException bare = await Assert.ThrowsAsync<HostCallException>(() => owner.CallAsync<GoalResumeBody, GoalResumeResultBody>(UiMethods.GoalResume, new GoalResumeBody(session.SessionId)));

        Assert.Equal(ErrorCodes.GoalStalled.Value, stopped.ErrorCode);
        Assert.Equal(("stalled", "budgetExhausted", new GoalBudgetBody(ToolCalls: 1)), (atLimit.Phase, atLimit.StallReason, atLimit.Limits));
        Assert.Equal(SessionRunStates.PausedAtLimit, (await ListedAsync(owner, session.SessionId)).Run);
        Assert.Equal(ErrorCodes.GoalPhaseInvalid.Value, bare.Code);
        Assert.Contains("add more to it, or continue without limit", bare.Message, StringComparison.Ordinal);
        Assert.Empty(owner.ControlQuestions);

        // Add more: five tool calls, nothing else limited; the harness carries the goal on at once.
        Task carried = TurnsEndedAfterResumeAsync(owner, 4);
        await owner.CallAsync<GoalResumeBody, GoalResumeResultBody>(UiMethods.GoalResume, new GoalResumeBody(session.SessionId, new GoalBudgetBody(ToolCalls: 5)));
        await carried;

        ApprovalRequestedBody asked = Assert.Single(owner.ControlQuestions);
        Assert.Equal("tokens: no limit, time: no limit, 5 tool calls, model requests: no limit", asked.Fields.Single(static field => string.Equals(field.Label, "New limits", StringComparison.Ordinal)).Value);
        GoalStateBody after = (await ReadAsync(owner, session.SessionId)).Goal!;
        Assert.Equal(("executing", new GoalBudgetBody(ToolCalls: 5)), (after.Phase, after.Limits));
        Assert.Equal(2, after.Spent.ToolCalls);
        GoalResumed resumed = Assert.Single((await bench.EventsAsync()).OfType<GoalResumed>());
        Assert.Equal(GoalBudgets.Unlimited with { ToolCalls = 5 }, resumed.Budgets);
    }
}
