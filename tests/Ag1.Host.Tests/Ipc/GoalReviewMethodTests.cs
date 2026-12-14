using Ag1.Contracts.Events;
using Ag1.Contracts.Ipc;
using Ag1.Domain.Authority;
using Ag1.Domain.Errors;
using Ag1.Host.Tests.Support;
using Ag1.Testing.Models;

namespace Ag1.Host.Tests.Ipc;

/// <summary>
/// <c>goal.review</c> through the Host (design spec P4.4 contract 10; plan revision 46,
/// design notes T3, R6): owner only; the owner who sends it is asked a host-control
/// <c>goal.review</c> showing the review the harness computed; approved, the answer is journaled with the approval it
/// spends; denied, nothing changes.
/// </summary>
public sealed class GoalReviewMethodTests
{
    private static string Completing => HostBench.Script(ModelScript.Call(("c1", "complete", """{"summary":"Tidied.","evidence":[]}""")), ModelScript.Say("Waiting."));

    [Fact]
    public async Task The_owner_who_answers_is_asked_with_the_harness_view_and_the_accepted_goal_is_completed()
    {
        await using HostBench bench = await HostBench.StartAsync();
        await bench.GrantAsync(bench.NewDirectory());
        TestClient owner = await bench.ConnectAsync();
        TestClient automation = await bench.ConnectAsync(IpcProtocol.AutomationRole);
        SessionInfoBody session = await owner.CreateSessionAsync((await bench.Grants.ListAsync(TestContext.Current.CancellationToken))[0].WorkspaceId, Completing);
        await owner.CallAsync<GoalStartBody, TurnResultBody>(UiMethods.GoalStart, new GoalStartBody(session.SessionId, "Tidy the notes"));

        HostCallException automated = await Assert.ThrowsAsync<HostCallException>(() => automation.CallAsync<GoalReviewBody, GoalReviewResultBody>(UiMethods.GoalReview, new GoalReviewBody(session.SessionId, GoalReviewDecisions.Accept)));
        string word = (await Assert.ThrowsAsync<HostCallException>(() => owner.CallAsync<GoalReviewBody, GoalReviewResultBody>(UiMethods.GoalReview, new GoalReviewBody(session.SessionId, "maybe")))).Code;
        GoalReviewResultBody answered = await owner.CallAsync<GoalReviewBody, GoalReviewResultBody>(UiMethods.GoalReview, new GoalReviewBody(session.SessionId, GoalReviewDecisions.Accept));

        Assert.Equal((ErrorCodes.RoleNotPermitted.Value, ErrorCodes.TextMalformed.Value), (automated.Code, word));

        // Refused as an owner-only method, before the session is touched (§7.13, F-7).
        Assert.Contains("'goal.review' is accepted only from an owner connection", automated.Message, StringComparison.Ordinal);
        ApprovalRequestedBody asked = Assert.Single(owner.ControlQuestions);
        Assert.Equal(ApprovalSubjects.GoalReview, asked.Subject);
        Assert.Equal("Tidied.", asked.Fields.Single(static field => string.Equals(field.Label, "The model's own account, not verified", StringComparison.Ordinal)).Value);
        Assert.Equal("no verifier: nothing checked the work", asked.Fields.Single(static field => string.Equals(field.Label, "Why it needs your review", StringComparison.Ordinal)).Value);
        IReadOnlyList<EventPayload> events = await bench.EventsAsync();
        GoalStarted goal = Assert.Single(events.OfType<GoalStarted>());
        Assert.Equal((goal.GoalId, "completed"), (answered.GoalId, answered.Phase));
        Assert.Equal(asked.ActionDigest, Assert.IsType<ApprovalControlConsumed>(events[^2]).ActionDigest);
        Assert.Equal(new GoalReviewAccepted(goal.GoalId), events[^1]);
    }

    [Fact]
    public async Task A_denied_answer_changes_nothing_and_an_approved_return_sends_the_goal_back_to_the_work()
    {
        await using HostBench bench = await HostBench.StartAsync();
        await bench.GrantAsync(bench.NewDirectory());
        TestClient owner = await bench.ConnectAsync();
        SessionInfoBody session = await owner.CreateSessionAsync((await bench.Grants.ListAsync(TestContext.Current.CancellationToken))[0].WorkspaceId, Completing);
        await owner.CallAsync<GoalStartBody, TurnResultBody>(UiMethods.GoalStart, new GoalStartBody(session.SessionId, "Tidy the notes"));
        owner.OnControlQuestion = static asked => new ApprovalAnswerBody(asked.ApprovalId, asked.ActionDigest, ApprovalDecision.Deny);

        string denied = (await Assert.ThrowsAsync<HostCallException>(() => owner.CallAsync<GoalReviewBody, GoalReviewResultBody>(UiMethods.GoalReview, new GoalReviewBody(session.SessionId, GoalReviewDecisions.Return)))).Code;
        int before = (await bench.EventsAsync()).OfType<GoalReviewReturned>().Count();
        owner.OnControlQuestion = static asked => new ApprovalAnswerBody(asked.ApprovalId, asked.ActionDigest, ApprovalDecision.Approve, asked.DisplayDigests());
        GoalReviewResultBody returned = await owner.CallAsync<GoalReviewBody, GoalReviewResultBody>(UiMethods.GoalReview, new GoalReviewBody(session.SessionId, GoalReviewDecisions.Return));

        Assert.Equal(ErrorCodes.ActionDenied.Value, denied);
        Assert.Equal(0, before);
        Assert.Equal("executing", returned.Phase);
        Assert.Equal("return: the goal goes back to the work, and the model continues it", owner.ControlQuestions[^1].Fields[0].Value);
        Assert.Single((await bench.EventsAsync()).OfType<GoalReviewReturned>());
    }
}
