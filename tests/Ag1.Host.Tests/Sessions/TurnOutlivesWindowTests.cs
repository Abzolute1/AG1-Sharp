using Ag1.Contracts.Events;
using Ag1.Contracts.Ipc;
using Ag1.Domain.Authority;
using Ag1.Domain.Primitives;
using Ag1.Host.Tests.Support;
using Ag1.Testing.Models;

namespace Ag1.Host.Tests.Sessions;

/// <summary>
/// A turn belongs to its session, not to the window that sent it (audit 2026-12-02, P7): the window closes and the turn runs on;
/// a window that comes back sees it busy, is shown its question and answers it; and only an explicit stop cancels it.
/// </summary>
public sealed class TurnOutlivesWindowTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task A_turn_whose_window_closes_runs_on_and_the_window_that_comes_back_answers_its_question()
    {
        await using HostBench bench = await HostBench.StartAsync();
        TestClient setup = (await bench.ConnectAsync()).ApproveEverything();
        WorkspaceInfoBody workspace = await setup.GrantAsync(bench.NewDirectory());

        // Locked down since the access levels of 2026-12-03 (Standard writes in the folder without asking): the write must wait for a question.
        await setup.SetModeAsync("locked-down");
        SessionInfoBody session = await setup.CreateSessionAsync(workspace.WorkspaceId, HostBench.Script(
            ModelScript.Call(("c1", "write", """{"path":"out.txt","content":"x","expectedSha256":"absent"}""")),
            ModelScript.Say("Done.")));
        await setup.DisposeAsync();

        // The window sends the turn itself and closes while the write waits for its answer.
        TestClient window = await TestClient.ConnectAsync(bench.Options.PipeName, IpcProtocol.OwnerRole);
        await window.SubscribeAsync();
        Task asked = window.WaitForAsync<ApprovalRequestedBody>(UiMethods.ApprovalRequested, static _ => true);
        Task<TurnResultBody> sent = window.PromptAsync(session.SessionId, "Write it.");
        await asked.WaitAsync(TimeSpan.FromSeconds(60), Ct);
        await window.DisposeAsync();
        await Assert.ThrowsAnyAsync<Exception>(() => sent);

        await using TestClient back = await TestClient.ConnectAsync(bench.Options.PipeName, IpcProtocol.OwnerRole);
        Task shownAgain = back.WaitForAsync<ApprovalRequestedBody>(UiMethods.ApprovalRequested, static _ => true);
        Task ended = back.WaitForAsync<JournalEventBody>(UiMethods.JournalEvent, stored => string.Equals(stored.Type, EventTypes.TurnEnded, StringComparison.Ordinal) && string.Equals(stored.Stream, StreamId.ForSession(session.SessionId).ToString(), StringComparison.Ordinal));
        await back.SubscribeAsync(fromSeq: 1);
        SessionInfoBody listed = (await back.CallAsync<EmptyBody, SessionListBody>(UiMethods.SessionList, new EmptyBody())).Sessions.Single(one => one.SessionId == session.SessionId);
        await shownAgain.WaitAsync(TimeSpan.FromSeconds(20), Ct);
        ApprovalRequestedBody shown = back.EventsOf<ApprovalRequestedBody>(UiMethods.ApprovalRequested).Single();
        ApprovalAnswerResultBody accepted = await back.CallAsync<ApprovalAnswerBody, ApprovalAnswerResultBody>(UiMethods.ApprovalAnswer, new ApprovalAnswerBody(shown.ApprovalId, shown.ActionDigest, ApprovalDecision.Approve, shown.DisplayDigests()));
        await ended.WaitAsync(TimeSpan.FromSeconds(60), Ct);

        Assert.True(listed.Busy);
        Assert.True(listed.Asking);
        Assert.True(accepted.Accepted);
        Assert.True(File.Exists(Path.Combine(workspace.RootPath, "out.txt")));
        TurnEnded turn = (await bench.EventsAsync()).OfType<TurnEnded>().Single();
        Assert.Equal(TurnOutcome.EndTurn, turn.Outcome);
    }

    [Fact]
    public async Task A_turn_left_running_stops_only_when_a_client_stops_it()
    {
        await using HostBench bench = await HostBench.StartAsync();
        string root = bench.NewDirectory();
        TestClient owner = (await bench.ConnectAsync()).ApproveEverything();
        WorkspaceInfoBody workspace = await owner.GrantAsync(root);
        await owner.SetModeAsync("autonomous");
        SessionInfoBody session = await owner.CreateSessionAsync(workspace.WorkspaceId, HostBench.Script(
            ModelScript.Call(("c1", "shell", """{"command":"Set-Content -LiteralPath started.txt -Value x; Start-Sleep -Seconds 300"}""")),
            ModelScript.Say("Stopped.")));
        TestClient window = await TestClient.ConnectAsync(bench.Options.PipeName, IpcProtocol.OwnerRole);
        Task<TurnResultBody> sent = window.PromptAsync(session.SessionId, "Wait a long time.");
        await HostBench.FileCreatedAsync(root, "started.txt");

        // The window goes away; the command and its turn go on.
        await window.DisposeAsync();
        await Assert.ThrowsAnyAsync<Exception>(() => sent);
        await using TestClient script = await TestClient.ConnectAsync(bench.Options.PipeName, IpcProtocol.AutomationRole);
        Task ended = script.WaitForAsync<JournalEventBody>(UiMethods.JournalEvent, static stored => string.Equals(stored.Type, EventTypes.TurnEnded, StringComparison.Ordinal));
        await script.SubscribeAsync(fromSeq: 1);
        bool runningAfterTheWindowLeft = (await script.CallAsync<EmptyBody, SessionListBody>(UiMethods.SessionList, new EmptyBody())).Sessions.Single().Busy == true;
        TurnStopResultBody stopped = await script.CallAsync<SessionRefBody, TurnStopResultBody>(UiMethods.TurnStop, new SessionRefBody(session.SessionId));
        await ended.WaitAsync(TimeSpan.FromSeconds(60), Ct);

        Assert.True(runningAfterTheWindowLeft);
        Assert.True(stopped.Stopped);
        Assert.Equal(TurnOutcome.Cancelled, (await bench.EventsAsync()).OfType<TurnEnded>().Single().Outcome);
    }
}
