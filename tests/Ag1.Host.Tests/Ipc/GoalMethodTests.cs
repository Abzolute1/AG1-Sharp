using Ag1.Contracts.Events;
using Ag1.Contracts.Ipc;
using Ag1.Domain.Errors;
using Ag1.Host.Tests.Support;
using Ag1.Testing.Models;

namespace Ag1.Host.Tests.Ipc;

/// <summary>
/// <c>goal.start</c> and <c>goal.cancel</c> through the Host (design spec P4.4 contract 1; plan revision 43, G2):
/// a goal starts as a turn of its session and is answered with that turn's result, a goal is cancelled by
/// <c>goal.abandoned</c>, an automation connection may send both (§7.13, F-7), and a mode outside the two is refused.
/// </summary>
public sealed class GoalMethodTests
{
    private static string Saying => HostBench.Script(ModelScript.Say("Working on it."), ModelScript.Say("Again."));

    [Fact]
    public async Task A_goal_starts_as_a_turn_answered_with_its_result_and_is_cancelled_even_from_an_automation_connection()
    {
        await using HostBench bench = await HostBench.StartAsync();
        string root = bench.NewDirectory();
        await bench.GrantAsync(root);
        TestClient automation = await bench.ConnectAsync(IpcProtocol.AutomationRole);

        // A goal that drafts its plan is carried on from turn to turn (2026-12-10) until three turns in a row only answered.
        string idle = HostBench.Script(ModelScript.Say("Working on it."), ModelScript.Say("Working on it."), ModelScript.Say("Working on it."));
        SessionInfoBody session = await automation.CreateSessionAsync((await bench.Grants.ListAsync(TestContext.Current.CancellationToken))[0].WorkspaceId, idle);

        TurnResultBody started = await automation.CallAsync<GoalStartBody, TurnResultBody>(UiMethods.GoalStart, new GoalStartBody(session.SessionId, "Tidy the notes", ["nothing breaks"], GoalModes.PlanFirst));
        await automation.CallAsync<GoalCancelBody, EmptyBody>(UiMethods.GoalCancel, new GoalCancelBody(session.SessionId, "not now"));

        Assert.Equal((TurnOutcome.EndTurn, (string?)null), (started.Outcome, started.ErrorCode));
        Assert.Equal("Working on it.", started.FinalText);
        IReadOnlyList<EventPayload> events = await bench.EventsAsync();
        GoalStarted goal = Assert.Single(events.OfType<GoalStarted>());
        Assert.Equal(("Tidy the notes", GoalMode.PlanFirst), (goal.Objective, goal.Mode));
        Assert.Equal(["nothing breaks"], goal.Criteria);
        Assert.Equal(new GoalAbandoned(goal.GoalId, "not now"), Assert.Single(events.OfType<GoalAbandoned>()));
    }

    [Fact]
    public async Task A_goal_with_another_mode_a_second_goal_and_a_cancel_without_one_are_refused_with_their_codes()
    {
        await using HostBench bench = await HostBench.StartAsync();
        string root = bench.NewDirectory();
        await bench.GrantAsync(root);
        TestClient owner = await bench.ConnectAsync();
        SessionInfoBody session = await owner.CreateSessionAsync((await bench.Grants.ListAsync(TestContext.Current.CancellationToken))[0].WorkspaceId, Saying);

        string mode = (await Assert.ThrowsAsync<HostCallException>(() => owner.CallAsync<GoalStartBody, TurnResultBody>(UiMethods.GoalStart, new GoalStartBody(session.SessionId, "x", Mode: "eventually")))).Code;
        string none = (await Assert.ThrowsAsync<HostCallException>(() => owner.CallAsync<GoalCancelBody, EmptyBody>(UiMethods.GoalCancel, new GoalCancelBody(session.SessionId)))).Code;
        await owner.CallAsync<GoalStartBody, TurnResultBody>(UiMethods.GoalStart, new GoalStartBody(session.SessionId, "First"));
        string second = (await Assert.ThrowsAsync<HostCallException>(() => owner.CallAsync<GoalStartBody, TurnResultBody>(UiMethods.GoalStart, new GoalStartBody(session.SessionId, "Second")))).Code;

        Assert.Equal((ErrorCodes.TextMalformed.Value, ErrorCodes.GoalPhaseInvalid.Value, ErrorCodes.GoalInProgress.Value), (mode, none, second));
        Assert.Single((await bench.EventsAsync()).OfType<GoalStarted>());
    }

    [Fact]
    public async Task An_owner_can_continue_an_executing_goal_after_its_turn_was_stopped()
    {
        await using HostBench bench = await HostBench.StartAsync();
        string root = bench.NewDirectory();
        await bench.GrantAsync(root);
        TestClient owner = await bench.ConnectAsync();
        await owner.SubscribeAsync();
        TestClient automation = await bench.ConnectAsync(IpcProtocol.AutomationRole);
        string script = HostBench.Script(
            ModelScript.Call(("first", "shell", """{"command":"Set-Content -LiteralPath first.txt -Value x; Start-Sleep -Seconds 300"}""")),
            ModelScript.Call(("second", "shell", """{"command":"Set-Content -LiteralPath second.txt -Value x; Start-Sleep -Seconds 300"}""")));
        SessionInfoBody session = await owner.CreateSessionAsync((await bench.Grants.ListAsync(TestContext.Current.CancellationToken))[0].WorkspaceId, script);

        Task<TurnResultBody> first = owner.CallAsync<GoalStartBody, TurnResultBody>(UiMethods.GoalStart, new GoalStartBody(session.SessionId, "Keep working", Mode: GoalModes.Direct));
        await HostBench.FileCreatedAsync(root, "first.txt");
        Assert.True((await automation.CallAsync<SessionRefBody, TurnStopResultBody>(UiMethods.TurnStop, new SessionRefBody(session.SessionId))).Stopped);
        Assert.Equal(TurnOutcome.Cancelled, (await first).Outcome);

        Task continued = owner.WaitForAsync<JournalEventBody>(UiMethods.JournalEvent, one =>
            string.Equals(one.Type, EventTypes.TurnStarted, StringComparison.Ordinal)
            && one.Payload.TryGetProperty("goalTurn", out var goalTurn)
            && goalTurn.GetInt32() == 2);
        await owner.CallAsync<SessionRefBody, EmptyBody>(UiMethods.GoalContinue, new SessionRefBody(session.SessionId));
        await continued;
        await HostBench.FileCreatedAsync(root, "second.txt");

        long beforeStop = owner.EventsOf<JournalEventBody>(UiMethods.JournalEvent).Max(static one => one.Seq);
        Task ended = owner.WaitForAsync<JournalEventBody>(UiMethods.JournalEvent, one => one.Seq > beforeStop && string.Equals(one.Type, EventTypes.TurnEnded, StringComparison.Ordinal));
        Assert.True((await automation.CallAsync<SessionRefBody, TurnStopResultBody>(UiMethods.TurnStop, new SessionRefBody(session.SessionId))).Stopped);
        await ended;

        IReadOnlyList<EventPayload> events = await bench.EventsAsync();
        Assert.Equal([TurnOutcome.Cancelled, TurnOutcome.Cancelled], events.OfType<TurnEnded>().Select(static ended => ended.Outcome));
        Assert.Empty(events.OfType<GoalPaused>());
        Assert.Empty(events.OfType<GoalResumed>());
        Assert.Empty(events.OfType<GoalAbandoned>());
    }

    [Fact]
    public async Task Continuing_without_a_goal_is_refused_before_the_Host_claims_to_have_started_background_work()
    {
        await using HostBench bench = await HostBench.StartAsync();
        string root = bench.NewDirectory();
        await bench.GrantAsync(root);
        TestClient owner = await bench.ConnectAsync();
        SessionInfoBody session = await owner.CreateSessionAsync((await bench.Grants.ListAsync(TestContext.Current.CancellationToken))[0].WorkspaceId, Saying);

        HostCallException refused = await Assert.ThrowsAsync<HostCallException>(() =>
            owner.CallAsync<SessionRefBody, EmptyBody>(UiMethods.GoalContinue, new SessionRefBody(session.SessionId)));

        Assert.Equal(ErrorCodes.GoalPhaseInvalid.Value, refused.Code);
        Assert.Empty((await bench.EventsAsync()).OfType<TurnStarted>());
    }
}
