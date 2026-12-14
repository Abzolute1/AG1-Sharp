using Ag1.Contracts.Ipc;
using Ag1.Contracts.Model;
using Ag1.Domain.Errors;
using Ag1.Domain.Ids;
using Ag1.Host.Events;
using Ag1.Host.Tests.Support;
using Ag1.Kernel;
using Ag1.Testing.Models;

namespace Ag1.Host.Tests.Ipc;

/// <summary>
/// <c>turn.activity</c> (D-P8-65): a subscriber is told when each attempt of a request was sent, which call the model is writing and at
/// what, with <c>turn.retry</c> between two attempts to withdraw what the failed one told; a body carries a draft's members only for a
/// draft, and a target cut to the most it may carry.
/// </summary>
public sealed class TurnActivityEventTests
{
    [Fact]
    public async Task A_subscriber_hears_each_attempt_sent_the_retry_between_and_the_call_being_written_with_its_target()
    {
        await using HostBench bench = await HostBench.StartAsync();
        TestClient owner = (await bench.ConnectAsync()).ApproveEverything();
        WorkspaceInfoBody workspace = await owner.GrantAsync(bench.NewDirectory());
        SessionInfoBody session = await owner.CreateSessionAsync(workspace.WorkspaceId, HostBench.Script(
            [new Error(ErrorClass.Transient, "AG1-PRV-017")],
            ModelScript.Call(("t1", "write", """{"path":"notes.txt","content":"Plan."}""")),
            ModelScript.Say("Written.")));
        TestClient watcher = await bench.ConnectAsync(IpcProtocol.AutomationRole);
        await watcher.SubscribeAsync();

        Task<TurnResultBody> turn = owner.PromptAsync(session.SessionId, "Write the plan.");
        await watcher.WaitForAsync<TurnTextBody>(UiMethods.TurnText, static body => string.Equals(body.Text, "Written.", StringComparison.Ordinal), turn);
        TurnResultBody result = await turn;

        string[] heard = [.. watcher.Events
            .Where(static envelope => envelope.Method is UiMethods.TurnActivity or UiMethods.TurnRetry)
            .Select(static envelope => string.Equals(envelope.Method, UiMethods.TurnRetry, StringComparison.Ordinal)
                ? "retry " + IpcBody.Decode<TurnRetryBody>(envelope.Body).Attempt.ToString(System.Globalization.CultureInfo.InvariantCulture)
                : Said(IpcBody.Decode<TurnActivityBody>(envelope.Body)))];
        // The Host's clock is real, so how often a draft's size is told varies; what is told, and in what order, does not.
        Assert.Equal(["waiting", "retry 2", "waiting", "drafting write 1 notes.txt", "waiting"], heard.Where((said, at) => at == 0 || !string.Equals(said, heard[at - 1], StringComparison.Ordinal)), StringComparer.Ordinal);
        Assert.All(watcher.EventsOf<TurnActivityBody>(UiMethods.TurnActivity), activity => Assert.Equal((session.SessionId, result.TurnId), (activity.SessionId, activity.TurnId)));
        Assert.Equal(38L, watcher.EventsOf<TurnActivityBody>(UiMethods.TurnActivity).Max(static activity => activity.Chars));
    }

    [Fact]
    public void A_body_carries_a_drafts_members_only_for_a_draft_and_a_target_cut_to_its_limit()
    {
        SessionId session = SessionId.FromValue(1);
        TurnId turn = TurnId.FromValue(2);

        Assert.Equal(new TurnActivityBody(session, turn, TurnActivityStates.Waiting), EventHub.Activity(session, turn, TurnActivity.Waiting));
        TurnActivityBody draft = EventHub.Activity(session, turn, new TurnActivity(TurnActivityStates.Drafting, "write", 3, 90_000, new string('a', 2_000)));
        Assert.Equal(("write", 3, 90_000L, TurnActivityBody.MaxTarget), (draft.Tool, draft.Call, draft.Chars, draft.Target!.Length));

        // How far a server on this PC has read the prompt carries its two counts only; a server that is away carries nothing more (D-P8-74).
        Assert.Equal(new TurnActivityBody(session, turn, TurnActivityStates.Reading, Processed: 2_048, Total: 28_924), EventHub.Activity(session, turn, TurnActivity.Reading(2_048, 28_924)));
        Assert.Equal(new TurnActivityBody(session, turn, TurnActivityStates.ServerAway), EventHub.Activity(session, turn, TurnActivity.ServerAway));
    }

    private static string Said(TurnActivityBody activity) =>
        string.Equals(activity.State, TurnActivityStates.Waiting, StringComparison.Ordinal)
            ? "waiting"
            : $"{activity.State} {activity.Tool} {activity.Call} {activity.Target}";
}
