using Ag1.Contracts.Events;
using Ag1.Contracts.Ipc;
using Ag1.Domain.Authority;
using Ag1.Domain.Containment;
using Ag1.Domain.Errors;
using Ag1.Domain.Ids;
using Ag1.Domain.StateMachines;
using Ag1.Host.Tests.Support;
using Ag1.Journal;
using Ag1.Testing.Models;

namespace Ag1.Host.Tests.Sessions;

/// <summary>
/// Design spec P3.1 through the real Host: a client on the pipe, the kernel, and the native tool host inside
/// real tiers. Also AC-3.09 (the tier a command runs in, read from <c>containment.launched</c>) and AC-3.13
/// (cancelling a turn stops the command within two seconds).
/// </summary>
public sealed class MilestoneTests
{
    private const string Write = """{"path":"summary.md","content":"# Summary\n","expectedSha256":"absent"}""";

    [Fact]
    public async Task A_turn_reads_runs_a_command_and_writes_through_real_containers()
    {
        await using HostBench bench = await HostBench.StartAsync();
        string root = bench.NewDirectory();
        await File.WriteAllTextAsync(Path.Combine(root, "notes.txt"), "alpha\nbeta\n", TestContext.Current.CancellationToken);
        TestClient owner = (await bench.ConnectAsync()).ApproveEverything();
        WorkspaceGrant workspace = await bench.GrantAsync(root);

        // Locked down since the access levels of 2026-12-03: the milestone counts the questions for the command and the write.
        await owner.SetModeAsync("locked-down");
        string transcript = HostBench.Script(
            ModelScript.Call(("c1", "read", """{"path":"notes.txt"}""")),
            ModelScript.Call(("c2", "shell", """{"command":"Get-ChildItem -Name"}""")),
            ModelScript.Call(("c3", "write", Write)),
            ModelScript.Say("Done."));
        SessionInfoBody session = await owner.CreateSessionAsync(workspace.WorkspaceId, transcript);

        TurnResultBody result = await owner.PromptAsync(session.SessionId, "Summarise the notes.");

        Assert.Equal((TurnOutcome.EndTurn, 4, "Done.", false, null), (result.Outcome, result.Requests, result.FinalText, result.BlockedOnApproval, result.ErrorCode));
        Assert.Equal("# Summary\n", await File.ReadAllTextAsync(Path.Combine(root, "summary.md"), TestContext.Current.CancellationToken));
        Assert.Equal(["shell", "write"], owner.EventsOf<ApprovalRequestedBody>(UiMethods.ApprovalRequested).Where(static shown => string.Equals(shown.Subject, ApprovalSubjects.Operation, StringComparison.Ordinal)).Select(static shown => shown.Tool), StringComparer.Ordinal);
        Assert.All(await owner.Answers, static answer => Assert.True(answer.Accepted));

        // The journal: every operation started before it ran and succeeded; one tool host per tier that was needed.
        IReadOnlyList<EventPayload> events = await bench.EventsAsync();
        // The harness's own freshness checks (plan revision 38, S6) are not the model's operations; each succeeded, contained.
        HashSet<OperationId> checks = [.. events.OfType<OpProposed>().Where(static proposed => string.Equals(proposed.Kind, "context.freshness", StringComparison.Ordinal)).Select(static proposed => proposed.OperationId)];
        Assert.NotEmpty(checks);
        Assert.All(checks, check => Assert.Contains(events.OfType<OpSucceeded>(), done => done.OperationId == check));
        Assert.Equal(4, events.OfType<OpSucceeded>().Count(done => !checks.Contains(done.OperationId)));
        Assert.Equal(events.OfType<OpStarted>().Select(static started => started.OperationId), events.OfType<OpSucceeded>().Select(static done => done.OperationId));
        Assert.Equal(2, events.OfType<ApprovalConsumed>().Count());
        Assert.Equal([ContainmentTier.ReadOnly, ContainmentTier.Write], events.OfType<ContainmentLaunched>().Where(launched => launched.SessionId == session.SessionId).Select(static launched => launched.Tier));
        JournalVerification verified = SqliteJournal.Verify(bench.Options.JournalDirectory, TestContext.Current.CancellationToken);
        Assert.True(verified.IsValid, verified.Detail);
    }

    [Fact]
    public async Task In_a_read_only_session_a_command_runs_in_the_read_only_tier_and_cannot_write()
    {
        await using HostBench bench = await HostBench.StartAsync();
        string root = bench.NewDirectory();
        TestClient owner = await bench.ConnectAsync();
        WorkspaceGrant workspace = await bench.GrantAsync(root);
        await owner.SetModeAsync("read-only");
        string transcript = HostBench.Script(
            ModelScript.Call(("c1", "shell", """{"command":"Set-Content -LiteralPath created.txt -Value x; if (Test-Path created.txt) { 'WROTE' } else { 'BLOCKED' }"}""")),
            ModelScript.Call(("c2", "write", Write)),
            ModelScript.Say("Done."));
        SessionInfoBody session = await owner.CreateSessionAsync(workspace.WorkspaceId, transcript);

        TurnResultBody result = await owner.PromptAsync(session.SessionId, "Try to write.");

        IReadOnlyList<EventPayload> events = await bench.EventsAsync();
        Assert.Equal(TurnOutcome.EndTurn, result.Outcome);
        Assert.Equal([ContainmentTier.ReadOnly], events.OfType<ContainmentLaunched>().Where(launched => launched.SessionId == session.SessionId).Select(static launched => launched.Tier).Distinct());
        Assert.Equal("ReadOnlyMode", events.OfType<OpDenied>().Single().Reason);

        // The mode change was the one question (revision 19, S-P3-28); nothing the turn did was asked.
        Assert.Equal([ApprovalSubjects.PolicySet], owner.EventsOf<ApprovalRequestedBody>(UiMethods.ApprovalRequested).Select(static asked => asked.Subject), StringComparer.Ordinal);
        Assert.Empty(Directory.EnumerateFileSystemEntries(root));
    }

    [Fact]
    public async Task Cancelling_a_turn_stops_its_command_within_two_seconds_and_the_session_goes_on()
    {
        await using HostBench bench = await HostBench.StartAsync();
        string root = bench.NewDirectory();
        TestClient owner = (await bench.ConnectAsync()).ApproveEverything();
        WorkspaceInfoBody workspace = await owner.GrantAsync(root);
        await owner.SetModeAsync("autonomous");
        string transcript = HostBench.Script(
            ModelScript.Call(("c1", "shell", """{"command":"Set-Content -LiteralPath started.txt -Value x; Start-Sleep -Seconds 300"}""")),
            ModelScript.Say("Still here."));
        SessionInfoBody session = await owner.CreateSessionAsync(workspace.WorkspaceId, transcript);
        using var cancel = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);

        Task<TurnResultBody> turn = owner.PromptUntilAsync(session.SessionId, "Wait a long time.", cancel.Token);
        await HostBench.FileCreatedAsync(root, "started.txt");
        long before = TimeProvider.System.GetTimestamp();
        await cancel.CancelAsync();
        TurnResultBody result = await turn;
        TimeSpan took = TimeProvider.System.GetElapsedTime(before);

        IReadOnlyList<EventPayload> events = await bench.EventsAsync();
        Assert.Equal(TurnOutcome.Cancelled, result.Outcome);
        Assert.True(took < TimeSpan.FromSeconds(2) + TimeSpan.FromSeconds(1), $"the turn ended {took.TotalMilliseconds:F0} ms after it was cancelled");
        Assert.Equal(EffectCertainty.Unknown, events.OfType<OpCancelled>().Single().Effect);

        TurnResultBody next = await owner.PromptAsync(session.SessionId, "Are you there?");
        Assert.Equal((TurnOutcome.EndTurn, "Still here."), (next.Outcome, next.FinalText));
    }

    /// <summary>
    /// Revision 145: a session with nothing in flight when the Host stopped is active after the restart, and its owner's next message
    /// runs with no resume; recovery records nothing on its stream.
    /// </summary>
    [Fact]
    public async Task An_idle_session_is_active_after_a_restart_and_takes_the_next_message_with_no_resume()
    {
        await using HostBench bench = await HostBench.StartAsync();
        TestClient owner = await bench.ConnectAsync();
        WorkspaceInfoBody workspace = await owner.GrantAsync(bench.NewDirectory());
        SessionInfoBody session = await owner.CreateSessionAsync(workspace.WorkspaceId, HostBench.Script(ModelScript.Say("One.")));
        await owner.PromptAsync(session.SessionId, "first");

        await bench.RestartAsync();
        TestClient again = await bench.ConnectAsync();
        SessionListBody listed = await again.CallAsync<EmptyBody, SessionListBody>(UiMethods.SessionList, new EmptyBody());
        TurnResultBody result = await again.PromptAsync(session.SessionId, "second");

        Assert.Equal("active", listed.Sessions.Single(one => one.SessionId == session.SessionId).State);
        Assert.Equal((TurnOutcome.Failed, ErrorCodes.ProviderUnavailable.Value), (result.Outcome, result.ErrorCode));
        IReadOnlyList<EventPayload> events = await bench.EventsAsync();
        Assert.Empty(events.OfType<SessionSuspended>());
        Assert.Empty(events.OfType<SessionResumed>());
        Assert.Equal(0, events.OfType<RecoveryCompleted>().Last().SessionsSuspended);
    }

    /// <summary>
    /// A Host that crashes while a turn waits on a question about a write: the next one ends the turn as interrupted, voids the
    /// question and the write, and suspends the session; the write never runs, and the session goes on when it is resumed by name.
    /// An idle session beside it stays active (§7.4, revision 145).
    /// </summary>
    [Fact]
    public async Task A_session_a_crash_left_mid_turn_is_suspended_runs_nothing_again_and_is_resumed_on_request()
    {
        await using HostBench bench = await HostBench.StartAsync();
        TestClient owner = await bench.ConnectAsync();
        WorkspaceInfoBody workspace = await owner.GrantAsync(bench.NewDirectory());
        SessionInfoBody idle = await owner.CreateSessionAsync(workspace.WorkspaceId, HostBench.Script(ModelScript.Say("One.")));
        await owner.PromptAsync(idle.SessionId, "first");
        SessionInfoBody session = await bench.SessionLeftMidTurnByACrashAsync(owner, workspace.WorkspaceId);

        TestClient again = await bench.ConnectAsync();
        SessionListBody listed = await again.CallAsync<EmptyBody, SessionListBody>(UiMethods.SessionList, new EmptyBody());
        IReadOnlyList<EventPayload> recovered = await bench.EventsAsync();
        SessionInfoBody resumed = await again.CallAsync<SessionRefBody, SessionInfoBody>(UiMethods.SessionResume, new SessionRefBody(session.SessionId));

        Assert.Equal(("suspended", "active"), (listed.Sessions.Single(one => one.SessionId == session.SessionId).State, listed.Sessions.Single(one => one.SessionId == idle.SessionId).State));
        Assert.Equal(TurnOutcome.Interrupted, recovered.OfType<TurnEnded>().Last().Outcome);
        Assert.Equal(new SessionSuspended(SuspendReason.EpochFenced), Assert.Single(recovered.OfType<SessionSuspended>()));
        Assert.Single(recovered.OfType<OpVoided>());
        Assert.Single(recovered.OfType<ApprovalVoided>());
        Assert.False(File.Exists(Path.Combine(workspace.RootPath, "left.txt")));
        Assert.Equal("active", resumed.State);

        // With no transcript and no provider in this build, the model is typed as unavailable, not silently absent.
        TurnResultBody result = await again.PromptAsync(session.SessionId, "second");
        Assert.Equal((TurnOutcome.Failed, ErrorCodes.ProviderUnavailable.Value), (result.Outcome, result.ErrorCode));

        // Three turns in all: the idle session's, the one the crash cut, and this one; nothing of the cut one ran again.
        Assert.Equal(3, (await bench.EventsAsync()).OfType<TurnStarted>().Count());
    }

    [Fact]
    public async Task The_owners_next_message_resumes_a_session_a_restart_suspended()
    {
        await using HostBench bench = await HostBench.StartAsync();
        TestClient owner = await bench.ConnectAsync();
        WorkspaceInfoBody workspace = await owner.GrantAsync(bench.NewDirectory());
        SessionInfoBody session = await bench.SessionLeftMidTurnByACrashAsync(owner, workspace.WorkspaceId);
        TestClient again = await bench.ConnectAsync();
        SessionListBody before = await again.CallAsync<EmptyBody, SessionListBody>(UiMethods.SessionList, new EmptyBody());

        // No session.resume: writing to one's own chat is the request to go on. The turn gets as far as the model, which this
        // build does not have; it is not refused as a session that takes no prompt.
        TurnResultBody result = await again.PromptAsync(session.SessionId, "second");
        SessionListBody after = await again.CallAsync<EmptyBody, SessionListBody>(UiMethods.SessionList, new EmptyBody());

        Assert.Equal("suspended", before.Sessions.Single(one => one.SessionId == session.SessionId).State);
        Assert.Equal((TurnOutcome.Failed, ErrorCodes.ProviderUnavailable.Value), (result.Outcome, result.ErrorCode));
        Assert.Equal("active", after.Sessions.Single(one => one.SessionId == session.SessionId).State);
    }

    /// <summary>
    /// A Host that stops cleanly while a turn waits on a question about a write: the turn ends then, its question and write are made
    /// terminal, and none of it runs after the restart (revision 145 changes nothing here but what the list says afterwards).
    /// </summary>
    [Fact]
    public async Task A_turn_cut_by_a_clean_stop_runs_nothing_after_the_restart()
    {
        await using HostBench bench = await HostBench.StartAsync();
        TestClient owner = await bench.ConnectAsync();
        WorkspaceInfoBody workspace = await owner.GrantAsync(bench.NewDirectory());
        await owner.SetModeAsync("locked-down");
        SessionInfoBody session = await owner.CreateSessionAsync(workspace.WorkspaceId, HostBench.Script(
            ModelScript.Call(("c1", "write", """{"path":"left.txt","content":"x","expectedSha256":"absent"}""")),
            ModelScript.Say("Written.")));
        Task asked = owner.WaitForAsync<ApprovalRequestedBody>(UiMethods.ApprovalRequested, static question => string.Equals(question.Tool, "write", StringComparison.Ordinal));
        await owner.SubscribeAsync();
        Task<TurnResultBody> sent = owner.PromptAsync(session.SessionId, "Write it.");
        await asked.WaitAsync(TimeSpan.FromSeconds(60), TestContext.Current.CancellationToken);

        await bench.RestartAsync();
        await Assert.ThrowsAnyAsync<Exception>(() => sent);
        TestClient again = await bench.ConnectAsync();
        SessionListBody listed = await again.CallAsync<EmptyBody, SessionListBody>(UiMethods.SessionList, new EmptyBody());

        IReadOnlyList<EventPayload> events = await bench.EventsAsync();
        Assert.Equal(TurnOutcome.Cancelled, Assert.Single(events.OfType<TurnEnded>()).Outcome);
        Assert.DoesNotContain(events.OfType<OpSucceeded>(), static done => done.Effect != EffectCertainty.None);
        Assert.False(File.Exists(Path.Combine(workspace.RootPath, "left.txt")));
        Assert.Equal(("active", false), (listed.Sessions.Single(one => one.SessionId == session.SessionId).State, listed.Sessions.Single(one => one.SessionId == session.SessionId).Busy == true));
    }
}
