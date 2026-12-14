using Ag1.Contracts.Ipc;
using Ag1.Contracts.Model;
using Ag1.Domain.Errors;
using Ag1.Host.Tests.Support;
using Ag1.Testing.Models;

namespace Ag1.Host.Tests.Ipc;

/// <summary>
/// <c>turn.retry</c> (audit 2026-12-02, P13): when a request fails part-way and is sent again, a subscriber is told to withdraw what
/// it was shown, after the cut text and before the text of the attempt that answers.
/// </summary>
public sealed class TurnRetryEventTests
{
    [Fact]
    public async Task A_subscriber_is_told_to_withdraw_the_cut_answer_before_the_retry_streams_anew()
    {
        await using HostBench bench = await HostBench.StartAsync();
        TestClient owner = (await bench.ConnectAsync()).ApproveEverything();
        WorkspaceInfoBody workspace = await owner.GrantAsync(bench.NewDirectory());
        SessionInfoBody session = await owner.CreateSessionAsync(workspace.WorkspaceId, HostBench.Script(
            [new TextDelta("Half an ans"), new Error(ErrorClass.Transient, "AG1-PRV-017")],
            ModelScript.Say("A whole answer.")));
        TestClient watcher = await bench.ConnectAsync(IpcProtocol.AutomationRole);
        await watcher.SubscribeAsync();

        Task<TurnResultBody> turn = owner.PromptAsync(session.SessionId, "Answer.");
        await watcher.WaitForAsync<TurnTextBody>(UiMethods.TurnText, static body => string.Equals(body.Text, "A whole answer.", StringComparison.Ordinal), turn);
        TurnResultBody result = await turn;

        string[] stream = [.. watcher.Events
            .Where(static envelope => envelope.Method is UiMethods.TurnText or UiMethods.TurnRetry)
            .Select(static envelope => string.Equals(envelope.Method, UiMethods.TurnRetry, StringComparison.Ordinal)
                ? "retry " + IpcBody.Decode<TurnRetryBody>(envelope.Body).Attempt.ToString(System.Globalization.CultureInfo.InvariantCulture)
                : IpcBody.Decode<TurnTextBody>(envelope.Body).Text)];
        TurnRetryBody retry = watcher.EventsOf<TurnRetryBody>(UiMethods.TurnRetry).Single();
        Assert.Equal(["Half an ans", "retry 2", "A whole answer."], stream);
        Assert.Equal((session.SessionId, result.TurnId), (retry.SessionId, retry.TurnId));
        Assert.Equal("A whole answer.", result.FinalText);
    }
}
