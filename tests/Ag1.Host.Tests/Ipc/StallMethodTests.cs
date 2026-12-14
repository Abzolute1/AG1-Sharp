using Ag1.Contracts.Events;
using Ag1.Contracts.Ipc;
using Ag1.Domain.Authority;
using Ag1.Domain.Errors;
using Ag1.Host.Tests.Support;
using Ag1.Testing.Models;

namespace Ag1.Host.Tests.Ipc;

/// <summary>
/// <c>goal.resume</c> and <c>budget.resolve</c> through the Host (design spec P4.4 contracts 11 and 12; plan
/// revision 47, B9, B10): owner only; the owner who sends one is asked a host-control question about it; a stalled
/// session takes no prompt until its goal is resumed, which the harness then carries on (row D-P8-115); with nothing unresolved there
/// is nothing to review.
/// </summary>
public sealed class StallMethodTests
{
    // Each counted turn runs a call that changes nothing, each its own (audit 2026-12-02 G10: only such turns count towards a stall).
    // The harness carries the goal through the three turns by itself (plan revision 171). The resume carries it on at once (row
    // D-P8-115): three bare answers of the harness's turns leave it to the owner. The owner's turn only answers, and so do the
    // harness's two that follow it, as before.
    private static string Idle => HostBench.Script(Look(1), ModelScript.Say("One."), Look(2), ModelScript.Say("Two."), Look(3), ModelScript.Say("Three."), ModelScript.Say("Four."), ModelScript.Say("Five."), ModelScript.Say("Six."), ModelScript.Say("Seven."), ModelScript.Say("Eight."), ModelScript.Say("Nine."));

    private static IReadOnlyList<Contracts.Model.ModelEvent> Look(int number) => ModelScript.Call((string.Create(System.Globalization.CultureInfo.InvariantCulture, $"l{number}"), "ls", string.Create(System.Globalization.CultureInfo.InvariantCulture, $$"""{"path":"look{{number}}"}""")));

    [Fact]
    public async Task A_stalled_goal_is_resumed_by_the_owner_who_asks_and_its_session_takes_prompts_again()
    {
        await using HostBench bench = await HostBench.StartAsync();
        await bench.GrantAsync(bench.NewDirectory());
        TestClient owner = await bench.ConnectAsync();
        await owner.SubscribeAsync();
        TestClient automation = await bench.ConnectAsync(IpcProtocol.AutomationRole);
        SessionInfoBody session = await owner.CreateSessionAsync((await bench.Grants.ListAsync(TestContext.Current.CancellationToken))[0].WorkspaceId, Idle);
        await owner.CallAsync<GoalStartBody, TurnResultBody>(UiMethods.GoalStart, new GoalStartBody(session.SessionId, "Tidy the notes"));

        string stalled = (await Assert.ThrowsAsync<HostCallException>(() => owner.CallAsync<PromptSendBody, TurnResultBody>(UiMethods.PromptSend, new PromptSendBody(session.SessionId, "more")))).Code;
        HostCallException automated = await Assert.ThrowsAsync<HostCallException>(() => automation.CallAsync<SessionRefBody, GoalResumeResultBody>(UiMethods.GoalResume, new SessionRefBody(session.SessionId)));
        string nothing = (await Assert.ThrowsAsync<HostCallException>(() => owner.CallAsync<SessionRefBody, BudgetResolveResultBody>(UiMethods.BudgetResolve, new SessionRefBody(session.SessionId)))).Code;
        Task carried = TurnsEndedAfterResumeAsync(owner, 3);
        GoalResumeResultBody resumed = await owner.CallAsync<SessionRefBody, GoalResumeResultBody>(UiMethods.GoalResume, new SessionRefBody(session.SessionId));
        await carried;
        TurnResultBody after = await owner.CallAsync<PromptSendBody, TurnResultBody>(UiMethods.PromptSend, new PromptSendBody(session.SessionId, "more"));

        Assert.Equal((ErrorCodes.GoalPhaseInvalid.Value, ErrorCodes.RoleNotPermitted.Value, ErrorCodes.GoalPhaseInvalid.Value), (stalled, automated.Code, nothing));
        Assert.Contains("Pausing a goal, resuming it and changing its limits are the owner's. Do it from the desktop app", automated.Message, StringComparison.Ordinal);
        ApprovalRequestedBody asked = Assert.Single(owner.ControlQuestions);
        Assert.Equal(ApprovalSubjects.GoalResume, asked.Subject);
        Assert.Equal("three turns in a row made no progress", asked.Fields.Single(static field => string.Equals(field.Label, "Stalled because", StringComparison.Ordinal)).Value);
        IReadOnlyList<EventPayload> events = await bench.EventsAsync();
        GoalStarted goal = Assert.Single(events.OfType<GoalStarted>());
        Assert.Equal(goal.GoalId, resumed.GoalId);
        Assert.Equal(StallReason.NoProgress, Assert.Single(events.OfType<GoalStalled>()).Reason);
        Assert.Single(events.OfType<GoalResumed>());
        Assert.Equal((TurnOutcome.EndTurn, "Nine."), (after.Outcome, after.FinalText));
        Assert.Equal(9, (await bench.EventsAsync()).OfType<TurnEnded>().Count());
    }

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
}
