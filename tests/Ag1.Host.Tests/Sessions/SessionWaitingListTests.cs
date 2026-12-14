using System.Globalization;
using Ag1.Contracts.Events;
using Ag1.Contracts.Ipc;
using Ag1.Domain.Authority;
using Ag1.Domain.Policy;
using Ag1.Host.Tests.Support;
using Ag1.Testing.Models;

namespace Ag1.Host.Tests.Sessions;

/// <summary>
/// <c>session.list</c> says what of a session waits for the owner (2026-12-11, after the trial of session ses_01a2640f…, where the "Plan
/// first" card waited and the list said <c>asking: false</c>): a submitted plan, an approval, the harness's offer to plan first, a decision
/// card, each with what it is, to a client that asks; a client that does not ask is answered with the members it was answered with before.
/// </summary>
public sealed class SessionWaitingListTests
{
    private static readonly string[] Criteria = [.. Enumerable.Range(1, 8).Select(static i => string.Create(CultureInfo.InvariantCulture, $"Rule {i} holds"))];

    [Fact]
    public async Task The_harness_offer_to_plan_first_is_listed_as_waiting_also_after_a_restart_and_no_longer_once_answered()
    {
        await using HostBench bench = await HostBench.StartAsync();
        TestClient owner = await bench.ConnectAsync();
        WorkspaceInfoBody workspace = await owner.GrantAsync(bench.NewDirectory("project"));
        SessionInfoBody session = await owner.CreateSessionAsync(workspace.WorkspaceId, HostBench.Script(ModelScript.Say("Planning."), ModelScript.Say("Planning."), ModelScript.Say("Planning.")));
        await owner.CallAsync<GoalStartBody, TurnResultBody>(UiMethods.GoalStart, new GoalStartBody(session.SessionId, "Build the store", Criteria));
        string question = Assert.Single((await bench.EventsAsync()).OfType<OfferMade>()).Question;

        SessionInfoBody listed = await ListedAsync(owner, session);
        SessionInfoBody unasked = await ListedAsync(owner, session, waiting: false);
        await owner.DisposeAsync();
        await bench.RestartAsync();
        TestClient again = await bench.ConnectAsync();
        SessionInfoBody restarted = await ListedAsync(again, session);
        OfferMade offer = Assert.Single((await bench.EventsAsync()).OfType<OfferMade>());
        await again.CallAsync<PromptSendBody, TurnResultBody>(UiMethods.PromptSend, new PromptSendBody(session.SessionId, "Plan first", Offer: new PromptOfferBody(offer.TurnId, 0)));
        SessionInfoBody answered = await ListedAsync(again, session);

        Assert.Equal((SessionWaiting.PlanOffer, question), (listed.Waiting, listed.WaitingFor));
        Assert.Null(listed.Asking);
        Assert.Equal((SessionWaiting.PlanOffer, question), (restarted.Waiting, restarted.WaitingFor));
        Assert.Equal((null, null), (unasked.Waiting, unasked.WaitingFor));
        Assert.Equal((null, null), (answered.Waiting, answered.WaitingFor));
    }

    [Fact]
    public async Task A_submitted_plan_is_listed_as_waiting_with_its_title_until_the_owner_answers_it()
    {
        await using HostBench bench = await HostBench.StartAsync();
        TestClient owner = await bench.ConnectAsync();
        WorkspaceInfoBody workspace = await owner.GrantAsync(bench.NewDirectory());
        SessionInfoBody session = await owner.CreateSessionAsync(workspace.WorkspaceId, HostBench.Script(
            ModelScript.Call(("c1", "submit_plan", """{"op":"add","items":[{"text":"Write the store","produces":["src/store.js"],"check":"node --test test/store.test.js","expect":"pass 3"}]}""")),
            ModelScript.Call(("c2", "submit_plan", """{"op":"submit","title":"Build the store"}""")),
            ModelScript.Say("Working."),
            ModelScript.Say("Working."),
            ModelScript.Say("Working.")));
        Task<TurnResultBody> goal = owner.CallAsync<GoalStartBody, TurnResultBody>(UiMethods.GoalStart, new GoalStartBody(session.SessionId, "Build the store", Mode: GoalModes.PlanFirst));
        await owner.WaitForAsync<ApprovalRequestedBody>(UiMethods.ApprovalRequested, static asked => asked.Reasons.Contains(AskReason.PlanAcceptance), goal);
        ApprovalRequestedBody plan = owner.EventsOf<ApprovalRequestedBody>(UiMethods.ApprovalRequested).Single(static asked => asked.Reasons.Contains(AskReason.PlanAcceptance));

        SessionInfoBody listed = await ListedAsync(owner, session);
        SessionInfoBody unasked = await ListedAsync(owner, session, waiting: false);
        await owner.CallAsync<ApprovalAnswerBody, ApprovalAnswerResultBody>(UiMethods.ApprovalAnswer, new ApprovalAnswerBody(plan.ApprovalId, plan.ActionDigest, ApprovalDecision.Approve, plan.DisplayDigests()));
        await goal;
        SessionInfoBody answered = await ListedAsync(owner, session);

        Assert.Equal((SessionWaiting.Plan, "Build the store", SessionRunStates.NeedsApproval, true), (listed.Waiting, listed.WaitingFor, listed.Run, listed.Asking));
        Assert.Equal((null, null, SessionRunStates.NeedsApproval, true), (unasked.Waiting, unasked.WaitingFor, unasked.Run, unasked.Asking));
        Assert.Null(answered.Waiting);
    }

    [Fact]
    public async Task An_approval_is_listed_as_waiting_with_the_tool_asked_about()
    {
        await using HostBench bench = await HostBench.StartAsync();
        TestClient owner = await bench.ConnectAsync();
        WorkspaceInfoBody workspace = await owner.GrantAsync(bench.NewDirectory());
        await owner.SetModeAsync("locked-down");
        SessionInfoBody session = await owner.CreateSessionAsync(workspace.WorkspaceId, HostBench.Script(
            ModelScript.Call(("c1", "write", """{"path":"summary.md","content":"done"}""")),
            ModelScript.Say("Done.")));
        Task<TurnResultBody> turn = owner.PromptAsync(session.SessionId, "Write the summary.");
        await owner.WaitForAsync<ApprovalRequestedBody>(UiMethods.ApprovalRequested, static shown => string.Equals(shown.Tool, "write", StringComparison.Ordinal), turn);
        ApprovalRequestedBody shown = owner.EventsOf<ApprovalRequestedBody>(UiMethods.ApprovalRequested).Last(static shown => string.Equals(shown.Tool, "write", StringComparison.Ordinal));

        SessionInfoBody listed = await ListedAsync(owner, session);
        await owner.CallAsync<ApprovalAnswerBody, ApprovalAnswerResultBody>(UiMethods.ApprovalAnswer, new ApprovalAnswerBody(shown.ApprovalId, shown.ActionDigest, ApprovalDecision.Deny));
        await turn;
        SessionInfoBody answered = await ListedAsync(owner, session);

        Assert.Equal((SessionWaiting.Approval, "write", true), (listed.Waiting, listed.WaitingFor, listed.Asking));
        Assert.Null(answered.Waiting);
    }

    [Fact]
    public async Task A_decision_card_is_listed_as_waiting_with_its_question_until_the_owner_replies()
    {
        await using HostBench bench = await HostBench.StartAsync();
        TestClient owner = await bench.ConnectAsync();
        WorkspaceInfoBody workspace = await owner.GrantAsync(bench.NewDirectory());
        SessionInfoBody session = await owner.CreateSessionAsync(workspace.WorkspaceId, HostBench.Script(
            ModelScript.Say("The update fixes the crash on start, but it restarts the service.\n\nShall I install it now, or wait for 2.1?"),
            ModelScript.Call(("o1", "submit_offer", """{"question":"Install the update now?","explanation":"The update fixes the crash on start, but it restarts the service.","choices":["Install now","Wait for 2.1"]}""")),
            ModelScript.Say("Waiting for 2.1.")));
        await owner.PromptAsync(session.SessionId, "Is there an update?");
        Assert.Single((await bench.EventsAsync()).OfType<OfferMade>());

        SessionInfoBody listed = await ListedAsync(owner, session);
        await owner.PromptAsync(session.SessionId, "Wait for 2.1");
        SessionInfoBody answered = await ListedAsync(owner, session);

        Assert.Equal((SessionWaiting.Decision, "Install the update now?"), (listed.Waiting, listed.WaitingFor));
        Assert.Equal(SessionRunStates.Idle, listed.Run);
        Assert.Null(answered.Waiting);
    }

    private static async Task<SessionInfoBody> ListedAsync(TestClient client, SessionInfoBody session, bool waiting = true) =>
        (await client.CallAsync<SessionListRequestBody, SessionListBody>(UiMethods.SessionList, new SessionListRequestBody(Waiting: waiting ? true : null))).Sessions.Single(one => one.SessionId == session.SessionId);
}
