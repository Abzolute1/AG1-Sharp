using Ag1.Contracts.Events;
using Ag1.Contracts.Ipc;
using Ag1.Desktop.Presentation.Approvals;
using Ag1.Desktop.Presentation.Conversation;
using Ag1.Desktop.Presentation.Hosting;
using Ag1.Desktop.Presentation.Shell;
using Ag1.Desktop.Tests.Support;
using Ag1.Domain.Ids;
using Ag1.Host.Tests.Support;
using Ag1.Testing.Models;

namespace Ag1.Desktop.Tests.Approvals;

/// <summary>
/// The owner desktop's requests for approval against a real Host (plan revision 83, design notes C28): the
/// desktop sends the turn, so it alone attends the session and is asked. It approves only what was read whole, believes only the
/// Host's answer, and drops a request the Host closes or whose connection ends. The session is made by an automation client, so
/// that no other owner attends it.
/// </summary>
public sealed class ApprovalDeskTests
{
    private const int TestTimeoutMs = 120_000;

    private static readonly string[] WithdrawnWords = ["The request was withdrawn: the turn ended or was stopped.", "The request expired before it was answered."];
    private const string Write = """{"path":"out.txt","content":"new\n","expectedSha256":"absent"}""";

    [Fact(Timeout = TestTimeoutMs)]
    public async Task A_request_read_whole_is_approved_and_the_operation_runs()
    {
        await using Bench bench = await Bench.StartAsync();
        ApprovalDesk desk = bench.Shell.Approvals;
        Task sent = bench.Conversation.SendAsync("Write it.");
        ApprovalViewModel request = await bench.RequestAsync();
        await InlineUi.UntilAsync(bench.Shell, _ => bench.Ui.Read(() => bench.Shell.Sessions.Count == 1 && string.Equals(bench.Shell.Sessions[0].Run, SessionRunStates.NeedsApproval, StringComparison.Ordinal)), TestContext.Current.CancellationToken);

        // The Host's approval cards are Small by default (2026-12-13): the card may be approved before it is read; here it is read whole.
        Assert.True(request.IsSmall && request.CanApprove);
        Assert.Same(request, bench.Ui.Read(() => desk.Current));
        Assert.False(request.IsSettled);

        bench.Ui.Read(() =>
        {
            ReadAll(request);
            return true;
        });
        await desk.ApproveAsync(TestContext.Current.CancellationToken);
        await sent;

        Assert.Equal("new\n", await File.ReadAllTextAsync(Path.Combine(bench.Root, "out.txt"), TestContext.Current.CancellationToken));
        Assert.Equal(((ApprovalViewModel?)null, "Approved. The background service took the answer."), bench.Ui.Read(() => (desk.Current, desk.LastOutcome)));
    }

    [Fact(Timeout = TestTimeoutMs)]
    public async Task A_denied_request_is_denied_and_a_stale_answer_is_shown_as_refused()
    {
        await using Bench bench = await Bench.StartAsync();
        ApprovalDesk desk = bench.Shell.Approvals;
        Task sent = bench.Conversation.SendAsync("Write it.");
        ApprovalViewModel request = await bench.RequestAsync();

        await desk.DenyAsync(TestContext.Current.CancellationToken);
        await sent;

        Assert.False(File.Exists(Path.Combine(bench.Root, "out.txt")));
        Assert.Single((await bench.Host.EventsAsync()).OfType<OpDenied>());
        Assert.Equal("Denied. The background service took the answer.", bench.Ui.Read(() => desk.LastOutcome));

        // The same request answered again, from another owner connection: the Host has no such open request.
        await using HostConnection late = await HostConnection.OpenAsync(await new BenchConnector(bench.Host.Options.PipeName).ConnectAsync(false, TestContext.Current.CancellationToken) ?? throw new InvalidOperationException(), IpcProtocol.OwnerRole, "test-desktop", static _ => ValueTask.CompletedTask, TestContext.Current.CancellationToken);
        var stale = new ApprovalViewModel(request.Request, TimeProvider.System);
        ReadAll(stale);
        await stale.ApproveAsync(late, TestContext.Current.CancellationToken);
        Assert.Equal("The background service did not take this answer: the request is no longer open.", stale.Outcome);
    }

    [Fact(Timeout = TestTimeoutMs)]
    public async Task A_request_withdrawn_by_the_host_is_dropped_with_its_reason_and_a_resync_leaves_one_open()
    {
        await using Bench bench = await Bench.StartAsync();
        ApprovalDesk desk = bench.Shell.Approvals;
        Task sent = bench.Conversation.SendAsync("Write it.");
        ApprovalViewModel request = await bench.RequestAsync();

        desk.OnEvent(new Envelope(EnvelopeKind.Event, 0, UiMethods.Resync, IpcBody.Encode(new ResyncBody(1))));
        Assert.Same(request, bench.Ui.Read(() => desk.Current));

        await bench.Conversation.StopAsync();
        await sent;
        await InlineUi.UntilAsync(desk, () => bench.Ui.Read(() => desk.Current is null), TestContext.Current.CancellationToken);

        // The Kernel closes a stopped turn's request as "cancelled" or as "expired", by which of its waits ends first (ApprovalFlow
        // can take the cancelled wait for the expiry's); the desktop says what the Host sent. A finding in desktop-P6.md C28.
        Assert.True(request.IsSettled);
        Assert.Contains(bench.Ui.Read(() => desk.LastOutcome), WithdrawnWords, StringComparer.Ordinal);
        Assert.False(File.Exists(Path.Combine(bench.Root, "out.txt")));
    }

    [Fact(Timeout = TestTimeoutMs)]
    public async Task When_the_only_owner_leaves_the_host_denies_and_a_new_connection_shows_no_old_request()
    {
        await using Bench bench = await Bench.StartAsync();
        TestClient watcher = await bench.Host.ConnectAsync(IpcProtocol.AutomationRole);
        await watcher.SubscribeAsync();
        Task ended = watcher.WaitForAsync<JournalEventBody>(UiMethods.JournalEvent, static stored => string.Equals(stored.Type, EventTypes.TurnEnded, StringComparison.Ordinal));
        _ = bench.Conversation.SendAsync("Write it.");
        ApprovalViewModel request = await bench.RequestAsync();

        // Closing the desktop stops its own turn and leaves the session without an owner: either way the Host lets nothing run.
        await bench.Shell.DisposeAsync();
        await ended.WaitAsync(TimeSpan.FromSeconds(60), TestContext.Current.CancellationToken);
        IReadOnlyList<EventPayload> events = await bench.Host.EventsAsync();
        Assert.False(File.Exists(Path.Combine(bench.Root, "out.txt")));
        Assert.DoesNotContain(events.OfType<OpSucceeded>(), static succeeded => succeeded.Effect == Ag1.Domain.StateMachines.EffectCertainty.Committed);
        // The write's own request: never granted (the grant at the start is the workspace's, asked of the setup's owner).
        ApprovalRequested asked = Assert.Single(events.OfType<ApprovalRequested>());
        Assert.DoesNotContain(events.OfType<ApprovalGranted>(), granted => granted.ApprovalId == asked.ApprovalId);
        Assert.Contains(events, payload => payload is OpCancelled cancelled && cancelled.OperationId == asked.OperationId || payload is OpDenied denied && denied.OperationId == asked.OperationId);
        Assert.False(request.AllRead && !request.IsSettled && bench.Ui.Read(() => bench.Shell.Approvals.Current) is not null);

        await using var again = new ShellViewModel(new BenchConnector(bench.Host.Options.PipeName), bench.Ui, "test-desktop");
        await again.ConnectAsync(startHost: false, TestContext.Current.CancellationToken);
        Assert.Null(bench.Ui.Read(() => again.Approvals.Current));
    }

    private static void ReadAll(ApprovalViewModel request) =>
        request.Viewed(0, 1_000_000, [.. request.Fields.Select(static field => ((double)field.Index * 10, (double)field.Index * 10 + 5))]);

    /// <summary>A real Host, a session an automation client made, and the desktop's shell as its only owner, on that session.</summary>
    private sealed class Bench : IAsyncDisposable
    {
        private HostBench? _host;
        private ShellViewModel? _shell;

        public HostBench Host => _host!;

        public InlineUi Ui { get; } = new();

        public ShellViewModel Shell => _shell!;

        public string Root { get; private set; } = string.Empty;

        public ConversationViewModel Conversation => Shell.Conversation!;

        public static async Task<Bench> StartAsync()
        {
            var bench = new Bench();
            try
            {
                bench._host = await HostBench.StartAsync();
                bench.Root = bench._host.NewDirectory();
                TestClient owner = (await bench._host.ConnectAsync()).ApproveEverything();
                WorkspaceInfoBody workspace = await owner.GrantAsync(bench.Root);

                // Locked down since the access levels of 2026-12-03: there the session's write is asked about (Standard writes unasked).
                await owner.SetModeAsync("locked-down");
                await owner.DisposeAsync();
                TestClient automation = await bench._host.ConnectAsync(IpcProtocol.AutomationRole);
                SessionInfoBody session = await automation.CreateSessionAsync(workspace.WorkspaceId, HostBench.Script(ModelScript.Call(("w1", "write", Write)), ModelScript.Say("Done.")));
                bench._shell = new ShellViewModel(new BenchConnector(bench._host.Options.PipeName), bench.Ui, "test-desktop");
                await bench._shell.ConnectAsync(startHost: false, TestContext.Current.CancellationToken);
                await InlineUi.UntilAsync(bench._shell, static view => view.Sessions.Count > 0, TestContext.Current.CancellationToken);
                bench._shell.SelectedSession = bench._shell.Sessions.Single(row => string.Equals(row.SessionId, TypedId.Format(session.SessionId), StringComparison.Ordinal));
                return bench;
            }
            catch
            {
                await bench.DisposeAsync();
                throw;
            }
        }

        /// <summary>The request the desktop is shown, once it is.</summary>
        public async Task<ApprovalViewModel> RequestAsync()
        {
            await InlineUi.UntilAsync(Shell.Approvals, () => Ui.Read(() => Shell.Approvals.Current is not null), TestContext.Current.CancellationToken);
            return Ui.Read(() => Shell.Approvals.Current!);
        }

        public async ValueTask DisposeAsync()
        {
            if (_shell is not null)
            {
                await _shell.DisposeAsync();
            }

            if (_host is not null)
            {
                await _host.DisposeAsync();
            }
        }
    }
}
