using Ag1.Contracts.Ipc;
using Ag1.Desktop.Presentation.Shell;
using Ag1.Desktop.Tests.Support;
using Ag1.Domain.Ids;
using Ag1.Host.Tests.Support;

namespace Ag1.Desktop.Tests.Shell;

/// <summary>
/// The shell against a real Host (P6.4 contracts 1 to 3; plan revision 70, C3): it shows the Host's sessions and its
/// status, and nothing of its own; a session the Host adds while the shell is open appears through the one subscription,
/// with no polling; with no Host, or a Host that stops, it says so.
/// </summary>
public sealed class ShellViewModelTests
{
    private static int _workspaces;

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task A_Host_with_no_sessions_is_shown_connected_as_automation_with_none()
    {
        await using HostBench bench = await HostBench.StartAsync();
        await using var shell = new ShellViewModel(new BenchConnector(bench.Options.PipeName), new InlineUi(), "test-desktop");

        await shell.ConnectAsync(startHost: false, Ct);

        Assert.Equal(ConnectionState.Connected, shell.State);
        // The desktop asks for the owner role (plan revision 82, C27); this bench's fixed verifier gives what is asked, and the
        // Host's own rule for the app is tested in the UI tests' DesktopOwnerTests.
        Assert.Equal((IpcProtocol.OwnerRole, "test-host", true, (string?)null), (shell.Status!.Role, shell.Status.BuildId, shell.Status.Offline, shell.Status.RoleReason));
        Assert.Empty(shell.Sessions);
        Assert.Null(shell.Detail);
    }

    [Fact]
    public async Task A_session_the_Host_has_is_listed_with_its_ids_state_and_mode()
    {
        await using HostBench bench = await HostBench.StartAsync();
        (WorkspaceInfoBody workspace, SessionInfoBody session) = await CreateSessionAsync(bench);
        await using var shell = new ShellViewModel(new BenchConnector(bench.Options.PipeName), new InlineUi(), "test-desktop");

        await shell.ConnectAsync(startHost: false, Ct);

        SessionItem listed = Assert.Single(shell.Sessions);
        Assert.Equal((TypedId.Format(session.SessionId), TypedId.Format(workspace.WorkspaceId), "active", false, session.Mode), (listed.SessionId, listed.WorkspaceId, listed.State, listed.Tainted, listed.Mode));
        Assert.Contains(listed.SessionId, listed.AccessibleName, StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_session_the_Host_creates_while_the_shell_is_open_appears_through_the_subscription()
    {
        await using HostBench bench = await HostBench.StartAsync();
        await using var shell = new ShellViewModel(new BenchConnector(bench.Options.PipeName), new InlineUi(), "test-desktop");
        await shell.ConnectAsync(startHost: false, Ct);
        Assert.Empty(shell.Sessions);

        (_, SessionInfoBody session) = await CreateSessionAsync(bench);

        await InlineUi.UntilAsync(shell, view => view.Sessions.Count == 1, Ct);
        Assert.Equal(TypedId.Format(session.SessionId), shell.Sessions[0].SessionId);
    }

    [Fact]
    public async Task The_selected_session_stays_selected_when_the_Host_adds_another()
    {
        await using HostBench bench = await HostBench.StartAsync();
        (_, SessionInfoBody first) = await CreateSessionAsync(bench);
        await using var shell = new ShellViewModel(new BenchConnector(bench.Options.PipeName), new InlineUi(), "test-desktop");
        await shell.ConnectAsync(startHost: false, Ct);
        shell.SelectedSession = shell.Sessions[0];

        await CreateSessionAsync(bench);

        await InlineUi.UntilAsync(shell, view => view.Sessions.Count == 2, Ct);
        Assert.Equal(TypedId.Format(first.SessionId), shell.SelectedSession?.SessionId);
    }

    [Fact]
    public async Task A_refresh_adds_the_new_session_and_leaves_the_rows_already_shown_alone()
    {
        await using HostBench bench = await HostBench.StartAsync();
        await CreateSessionAsync(bench);
        await using var shell = new ShellViewModel(new BenchConnector(bench.Options.PipeName), new InlineUi(), "test-desktop");
        await shell.ConnectAsync(startHost: false, Ct);
        SessionItem shown = shell.Sessions[0];
        var changes = new List<System.Collections.Specialized.NotifyCollectionChangedAction>();
        shell.Sessions.CollectionChanged += (_, args) => changes.Add(args.Action);

        await CreateSessionAsync(bench);

        await InlineUi.UntilAsync(shell, view => view.Sessions.Count == 2, Ct);
        Assert.Equal([System.Collections.Specialized.NotifyCollectionChangedAction.Add], changes);
        Assert.Same(shown, shell.Sessions.Single(session => string.Equals(session.SessionId, shown.SessionId, StringComparison.Ordinal)));
    }

    [Fact]
    public async Task With_a_fake_connector_that_finds_no_Host_it_says_the_Host_is_not_running_and_asks_to_start_it_only_when_told()
    {
        var connector = new FakeNoHostConnector();
        await using var shell = new ShellViewModel(connector, new InlineUi(), "test-desktop");

        await shell.ConnectAsync(startHost: false, Ct);
        (ConnectionState State, string? Detail) quiet = (shell.State, shell.Detail);
        await shell.ConnectAsync(startHost: true, Ct);

        Assert.Equal((ConnectionState.HostNotRunning, (string?)null), quiet);
        Assert.Equal(ConnectionState.HostNotRunning, shell.State);
        Assert.Contains("ag1s-host.exe", shell.Detail, StringComparison.Ordinal);
        Assert.Equal([false, true], connector.StartRequests);
        Assert.Empty(shell.Sessions);
    }

    [Fact]
    public async Task When_the_Host_stops_the_shell_says_the_connection_ended_keeps_the_last_list_and_connects_again()
    {
        // Audit D16: a Host that goes away no longer empties the app.
        await using HostBench bench = await HostBench.StartAsync();
        await CreateSessionAsync(bench);
        await using var shell = new ShellViewModel(new BenchConnector(bench.Options.PipeName), new InlineUi(), "test-desktop");
        await shell.ConnectAsync(startHost: false, Ct);
        shell.SelectedSession = Assert.Single(shell.Sessions);

        await bench.StopAsync();

        await InlineUi.UntilAsync(shell, view => view.State == ConnectionState.Reconnecting, Ct);
        Assert.Single(shell.Sessions);
        Assert.Single(shell.Groups.Rows);
        Assert.NotNull(shell.SelectedSession);
        Assert.Contains("ended", shell.Detail, StringComparison.Ordinal);
    }

    [Fact]
    public async Task When_the_Host_comes_back_the_shell_is_connected_again_with_the_same_rows_and_the_selected_session_opened_anew()
    {
        await using HostBench bench = await HostBench.StartAsync();
        await CreateSessionAsync(bench);
        await using var shell = new ShellViewModel(new BenchConnector(bench.Options.PipeName), new InlineUi(), "test-desktop");
        await shell.ConnectAsync(startHost: false, Ct);
        shell.SelectedSession = Assert.Single(shell.Sessions);
        SessionRow row = Assert.Single(shell.Groups.Rows);
        Presentation.Conversation.ConversationViewModel? before = shell.Conversation;
        var seen = new List<(ConnectionState State, int Sessions, bool Selected)>();
        shell.PropertyChanged += (_, args) =>
        {
            if (string.Equals(args.PropertyName, nameof(ShellViewModel.State), StringComparison.Ordinal))
            {
                seen.Add((shell.State, shell.Sessions.Count, shell.SelectedSession is not null));
            }
        };
        var reopened = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        shell.Reopened += (_, _) => reopened.TrySetResult();

        await bench.RestartAsync();
        await reopened.Task.WaitAsync(TimeSpan.FromSeconds(30), Ct);

        Assert.Equal([(ConnectionState.Reconnecting, 1, true), (ConnectionState.Connected, 1, true)], seen);
        Assert.Same(row, Assert.Single(shell.Groups.Rows));
        Assert.Equal(row.SessionId, shell.SelectedSession?.SessionId);
        Assert.NotNull(shell.Conversation);
        Assert.NotSame(before, shell.Conversation);
        Assert.Equal(0, shell.ReconnectFailures);
    }

    [Fact]
    public void The_wait_between_attempts_to_connect_again_doubles_from_half_a_second_to_fifteen()
    {
        Assert.Equal(
            [500, 1_000, 2_000, 4_000, 8_000, 15_000, 15_000, 15_000],
            Enumerable.Range(0, 8).Select(static attempt => (int)ReconnectPolicy.Delay(attempt).TotalMilliseconds));
    }

    [Fact]
    public async Task A_write_the_journal_refuses_makes_the_shell_read_the_status_again_and_the_journals_recovery_clears_the_banner()
    {
        // Audit J1, J4: another connection holds the journal's write lock, so the Host's next write fails on its storage and the
        // Host reopens the journal until the lock is let go.
        await using HostBench bench = await HostBench.StartAsync();
        TestClient owner = await bench.ConnectAsync();
        WorkspaceInfoBody workspace = await owner.GrantAsync(bench.NewDirectory("journal-banner"));
        await using var shell = new ShellViewModel(new BenchConnector(bench.Options.PipeName), new InlineUi(), "test-desktop");
        await shell.ConnectAsync(startHost: false, Ct);
        Assert.Null(shell.Journal);
        string database = new Ag1.Journal.JournalPaths(bench.Options.JournalDirectory).Database;

        await using (var holder = new Microsoft.Data.Sqlite.SqliteConnection(new Microsoft.Data.Sqlite.SqliteConnectionStringBuilder { DataSource = database, Pooling = false }.ToString()))
        {
            await holder.OpenAsync(Ct);
            await using Microsoft.Data.Sqlite.SqliteCommand begin = holder.CreateCommand();
            begin.CommandText = "BEGIN IMMEDIATE;";
            await begin.ExecuteNonQueryAsync(Ct);

            await shell.NewSessionAsync(TypedId.Format(workspace.WorkspaceId), Ct);
            await InlineUi.UntilAsync(shell, view => view.Journal is not null, Ct);
            Assert.Equal((JournalBanner.RecoveringWords, false), (shell.Journal!.Headline, shell.Journal.IsReadOnly));

            begin.CommandText = "ROLLBACK;";
            await begin.ExecuteNonQueryAsync(Ct);
        }

        await InlineUi.UntilAsync(shell, view => view.Journal is null, Ct);
        Assert.Null(shell.Status?.JournalState);
    }

    [Fact]
    public void A_session_event_a_turns_start_or_end_a_goal_event_or_a_resync_asks_for_the_list_and_nothing_else_does()
    {
        static Envelope Event(string method, object body) => new(EnvelopeKind.Event, 0, method, IpcBody.Encode(body));
        static JournalEventBody Journal(string type) => new(1, "s", 1, type, 1, default, IpcBody.Encode(new EmptyBody()));

        Assert.True(HostReads.AsksForTheList(Event(UiMethods.Resync, new ResyncBody(7))));
        Assert.True(HostReads.AsksForTheList(Event(UiMethods.JournalEvent, Journal("session.created"))));
        Assert.True(HostReads.AsksForTheList(Event(UiMethods.JournalEvent, Journal("session.closed"))));
        Assert.True(HostReads.AsksForTheList(Event(UiMethods.JournalEvent, Journal("turn.started"))));
        Assert.True(HostReads.AsksForTheList(Event(UiMethods.JournalEvent, Journal("turn.ended"))));
        Assert.True(HostReads.AsksForTheList(Event(UiMethods.JournalEvent, Journal("goal.stalled"))));
        Assert.True(HostReads.AsksForTheList(Event(UiMethods.JournalEvent, Journal("workspace.granted"))));
        Assert.False(HostReads.AsksForTheList(Event(UiMethods.JournalEvent, Journal("turn.model_responded"))));
        Assert.False(HostReads.AsksForTheList(Event(UiMethods.JournalEvent, Journal("op.started"))));
        Assert.False(HostReads.AsksForTheList(Event(UiMethods.ApprovalClosed, new EmptyBody())));
        // A question shown: the Host holds it open after the journal's approval.requested, so the list is asked for again (J7, P7).
        Assert.True(HostReads.AsksForTheList(Event(UiMethods.ApprovalRequested, new EmptyBody())));
    }

    private static async Task<(WorkspaceInfoBody Workspace, SessionInfoBody Session)> CreateSessionAsync(HostBench bench)
    {
        TestClient owner = await bench.ConnectAsync();
        WorkspaceInfoBody workspace = await owner.GrantAsync(bench.NewDirectory("workspace-" + Interlocked.Increment(ref _workspaces).ToString(System.Globalization.CultureInfo.InvariantCulture)));
        SessionInfoBody session = await owner.CreateSessionAsync(workspace.WorkspaceId, HostBench.Script());
        return (workspace, session);
    }
}
