using Ag1.Contracts.Events;
using Ag1.Contracts.Ipc;
using Ag1.Domain.Authority;
using Ag1.Domain.Errors;
using Ag1.Domain.Policy;
using Ag1.Host.Tests.Support;
using Ag1.Testing.Manifest;
using Ag1.Testing.Models;

namespace Ag1.Host.Tests.Sessions;

/// <summary>
/// Who may answer a plan (2026-12-11, after the trial of session ses_01a2640f…): only the owner, through a connection of the owner's that
/// attends the session; never a connection that is not the owner's, whichever way it says yes or no; never a client with nobody at it,
/// whose denial is not taken, so the plan waits; never the dev runner's switch that grants host-control questions. Each case ends with
/// the owner's own answer being taken, so the plan was waiting all along. The model is a scripted one.
/// </summary>
public sealed class PlanAnswerAuthorityTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static string PlanScript => HostBench.Script(
        ModelScript.Call(("c1", "submit_plan", """{"op":"add","items":[{"text":"Write the store","produces":["src/store.js"],"check":"node --test test/store.test.js","expect":"pass 3"}]}""")),
        ModelScript.Call(("c2", "submit_plan", """{"op":"submit","title":"Build the store"}""")),
        ModelScript.Say("Working."),
        ModelScript.Say("Working."),
        ModelScript.Say("Working."));

    [Theory]
    [InlineData(ApprovalDecision.Approve)]
    [InlineData(ApprovalDecision.Deny)]
    public async Task A_connection_that_is_not_the_owners_cannot_answer_a_plan_through_approval_answer(ApprovalDecision decision)
    {
        await using HostBench bench = await HostBench.StartAsync();
        (TestClient owner, _, Task<TurnResultBody> goal, ApprovalRequestedBody plan) = await PlanWaitsAsync(bench);
        await using TestClient automation = await bench.ConnectAsync(IpcProtocol.AutomationRole);
        // Whatever it could say: the digest shown, every field reported as displayed, and words for a rejection.
        var answer = new ApprovalAnswerBody(plan.ApprovalId, plan.ActionDigest, decision, plan.DisplayDigests(), Reason: decision == ApprovalDecision.Deny ? "Split it." : null);

        HostCallException refused = await Assert.ThrowsAsync<HostCallException>(() => automation.CallAsync<ApprovalAnswerBody, ApprovalAnswerResultBody>(UiMethods.ApprovalAnswer, answer));

        Assert.Equal(ErrorCodes.RoleNotPermitted.Value, refused.Code);
        await OwnerAcceptsAsync(bench, owner, plan, goal);
    }

    [Theory]
    [InlineData(ApprovalDecision.Approve)]
    [InlineData(ApprovalDecision.Deny)]
    public async Task An_owner_connection_that_does_not_attend_the_session_is_not_taken_for_a_plan(ApprovalDecision decision)
    {
        await using HostBench bench = await HostBench.StartAsync();
        (TestClient owner, _, Task<TurnResultBody> goal, ApprovalRequestedBody plan) = await PlanWaitsAsync(bench);
        await using TestClient other = await bench.ConnectAsync();

        ApprovalAnswerResultBody taken = await other.CallAsync<ApprovalAnswerBody, ApprovalAnswerResultBody>(UiMethods.ApprovalAnswer, new ApprovalAnswerBody(plan.ApprovalId, plan.ActionDigest, decision, plan.DisplayDigests()));

        Assert.False(taken.Accepted);
        await OwnerAcceptsAsync(bench, owner, plan, goal);
    }

    [Fact]
    public async Task An_owners_client_with_nobody_at_it_does_not_answer_a_plan_and_the_plan_waits()
    {
        // The trial: the client that started the goal had its output redirected and stayed attached; it answered the plan with no.
        await using HostBench bench = await HostBench.StartAsync();
        (TestClient owner, _, Task<TurnResultBody> goal, ApprovalRequestedBody plan) = await PlanWaitsAsync(bench);

        ApprovalAnswerResultBody taken = await owner.CallAsync<ApprovalAnswerBody, ApprovalAnswerResultBody>(UiMethods.ApprovalAnswer, new ApprovalAnswerBody(plan.ApprovalId, plan.ActionDigest, ApprovalDecision.Deny, Unattended: true));

        Assert.False(taken.Accepted);
        Assert.Empty((await bench.EventsAsync()).OfType<PlanRejected>());
        Assert.DoesNotContain(owner.EventsOf<ApprovalClosedBody>(UiMethods.ApprovalClosed), closed => closed.ApprovalId == plan.ApprovalId);
        await OwnerAcceptsAsync(bench, owner, plan, goal);
    }

    [Fact]
    public async Task The_dev_runners_switch_that_grants_host_control_questions_never_accepts_a_plan()
    {
        string data = TestManifest.CreateFolder("ag1s-dev-switch-");
        try
        {
            var options = new HostOptions(Path.Combine(data, "data"), $"ag1s-test-{Environment.ProcessId}-plan-dev-{Path.GetFileName(data)}", AppContext.BaseDirectory, AppContext.BaseDirectory, Offline: true, "test-host")
            {
                Containers = Ag1.Testing.Containment.NoContainers.Instance,
                DevHeadlessOwner = true,
                DevAutoApprove = true,
            };
            await using HostBench bench = await HostBench.StartAsync(environment: options);
            TestClient owner = await bench.ConnectAsync();
            // Nobody answers anything at this client: a host-control question is granted by the switch, and a plan is not.
            owner.OnControlQuestion = static _ => null;
            PolicyBody looser = await owner.CallAsync<PolicySetBody, PolicyBody>(UiMethods.PolicySet, new PolicySetBody("autonomous"));
            await bench.GrantAsync(bench.NewDirectory());
            SessionInfoBody session = await owner.CreateSessionAsync((await bench.Grants.ListAsync(Ct))[0].WorkspaceId, PlanScript);
            Task<TurnResultBody> goal = owner.CallAsync<GoalStartBody, TurnResultBody>(UiMethods.GoalStart, new GoalStartBody(session.SessionId, "Build the store", Mode: GoalModes.PlanFirst));
            await owner.WaitForAsync<ApprovalRequestedBody>(UiMethods.ApprovalRequested, static asked => asked.Reasons.Contains(AskReason.PlanAcceptance), goal);
            ApprovalRequestedBody plan = owner.EventsOf<ApprovalRequestedBody>(UiMethods.ApprovalRequested).Single(static asked => asked.Reasons.Contains(AskReason.PlanAcceptance));

            // A switch that took plans would have accepted it as it was asked. The Host is asked what waits, a call it answers after it put the
            // plan to the owner: this plan still does, on no clock, and the owner's own yes below is the first answer it gets.
            SessionListBody listed = await owner.CallAsync<SessionListRequestBody, SessionListBody>(UiMethods.SessionList, new SessionListRequestBody(Waiting: true));
            Assert.Equal(SessionWaiting.Plan, listed.Sessions.Single(row => row.SessionId == session.SessionId).Waiting);

            // The switch is on: the policy change, a host-control question, was granted without being put to anyone.
            Assert.Equal(SessionMode.Autonomous, looser.Mode);
            Assert.Empty(owner.ControlQuestions);
            Assert.Contains((await bench.EventsAsync()).OfType<ApprovalControlConsumed>(), static _ => true);
            IReadOnlyList<EventPayload> events = await bench.EventsAsync();
            Assert.Empty(events.OfType<PlanAccepted>());
            Assert.Empty(events.OfType<PlanRejected>());
            Assert.False(goal.IsCompleted);
            await OwnerAcceptsAsync(bench, owner, plan, goal);
        }
        finally
        {
            TestManifest.DeleteFolder(data);
        }
    }

    /// <summary>An owner's session whose plan-first goal has put its plan to the owner, who has not answered it.</summary>
    private static async Task<(TestClient Owner, SessionInfoBody Session, Task<TurnResultBody> Goal, ApprovalRequestedBody Plan)> PlanWaitsAsync(HostBench bench)
    {
        await bench.GrantAsync(bench.NewDirectory());
        TestClient owner = await bench.ConnectAsync();
        SessionInfoBody session = await owner.CreateSessionAsync((await bench.Grants.ListAsync(Ct))[0].WorkspaceId, PlanScript);
        Task<TurnResultBody> goal = owner.CallAsync<GoalStartBody, TurnResultBody>(UiMethods.GoalStart, new GoalStartBody(session.SessionId, "Build the store", Mode: GoalModes.PlanFirst));
        await owner.WaitForAsync<ApprovalRequestedBody>(UiMethods.ApprovalRequested, static asked => asked.Reasons.Contains(AskReason.PlanAcceptance), goal);
        return (owner, session, goal, owner.EventsOf<ApprovalRequestedBody>(UiMethods.ApprovalRequested).Single(static asked => asked.Reasons.Contains(AskReason.PlanAcceptance)));
    }

    /// <summary>The owner's own yes is taken, the plan is accepted by the owner rather than a rule, and nothing rejected it before.</summary>
    private static async Task OwnerAcceptsAsync(HostBench bench, TestClient owner, ApprovalRequestedBody plan, Task<TurnResultBody> goal)
    {
        ApprovalAnswerResultBody taken = await owner.CallAsync<ApprovalAnswerBody, ApprovalAnswerResultBody>(UiMethods.ApprovalAnswer, new ApprovalAnswerBody(plan.ApprovalId, plan.ActionDigest, ApprovalDecision.Approve, plan.DisplayDigests()));
        await goal;

        Assert.True(taken.Accepted);
        IReadOnlyList<EventPayload> events = await bench.EventsAsync();
        Assert.Null(Assert.Single(events.OfType<PlanAccepted>()).ByRule);
        Assert.Empty(events.OfType<PlanRejected>());
        await owner.DisposeAsync();
    }
}
