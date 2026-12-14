using System.Collections.ObjectModel;
using Ag1.Contracts.Ipc;
using Ag1.Desktop.Presentation.Conversation;
using Ag1.Desktop.Presentation.Hosting;
using CommunityToolkit.Mvvm.ComponentModel;

namespace Ag1.Desktop.Presentation.Shell;

/// <summary>
/// The shell (P6.4 contract 3): the connection to the Host and the session list, both only as the Host reports them
/// (contract 1; plan revision 70, C3), through its <see cref="ShellLink"/>. A Host that goes away does not empty it (audit D16):
/// the last list stays while the link connects again, and the selected session is opened again on the new connection. While the
/// Host cannot save, <see cref="Journal"/> says so (audit J1, J4).
/// </summary>
public sealed partial class ShellViewModel : ObservableObject, IAsyncDisposable, IShellLinkOwner, IChatShell
{
    private readonly IUiDispatcher _ui;
    private readonly TimeProvider _time;
    private readonly ShellLink _link;
    private bool _disposed;

    public ShellViewModel(IHostConnector connector, IUiDispatcher ui, string buildId, TimeProvider? time = null)
    {
        _ui = ui;
        _time = time ?? TimeProvider.System;
        _link = new ShellLink(connector, ui, buildId, _time, this);
        State = ConnectionState.Connecting;
        Approvals = new Approvals.ApprovalDesk(ui, _time);
        Preview = new Preview.PreviewDesk(ui, _time);
        if (HeadlessNativeOwner)
        {
            Preview.PrepareSessionAsync = PreparePreviewSessionAsync;
            Preview.Unseen = true;
        }

        Preview.TurnRunningAsync = TurnRunningAsync;
        Care = new SessionCare(() => _link.Connection, ui, _link.Refresh);
    }

    /// <summary>Rename, pin, archive, delete and the Ultra switch of a session, through the Host.</summary>
    public SessionCare Care { get; }

    /// <summary>What the Host says a first screen needs (<see cref="FirstRun"/>); null when not connected or it does not say.</summary>
    public Task<HostSetupBody?> SetupAsync(CancellationToken cancellationToken) =>
        _link.Connection is { } connection ? FirstRun.SetupAsync(connection, cancellationToken) : Task.FromResult<HostSetupBody?>(null);

    /// <summary>The selected session's conversation and task pane were opened again on a new connection, and its conversation read.</summary>
    public event EventHandler? Reopened;

    /// <summary>The sessions the Host listed, oldest first as it lists them.</summary>
    public ObservableCollection<SessionItem> Sessions { get; } = [];

    /// <summary>The sidebar's rows, grouped by workspace and updated in place (audit D13).</summary>
    public SessionGroups Groups { get; } = new();

    /// <summary>The requests for the owner's approval this connection was shown (C28).</summary>
    public Approvals.ApprovalDesk Approvals { get; }

    /// <summary>The preview pane's side of the connection: the pages the sessions' models open (plan revision 167).</summary>
    public Preview.PreviewDesk Preview { get; }

    /// <summary>Whether a new reasoning block starts unfolded, the same in every session's transcript (row D-P8-117).</summary>
    public ThinkingFold Thoughts { get; } = new();

    /// <summary>What the desktop says outside its window (C37), named by the sessions as the sidebar lists them.</summary>
    public Notices Notices => field ??= new(id => Sessions.FirstOrDefault(session => string.Equals(session.SessionId, id, StringComparison.Ordinal))?.DisplayName);

    /// <summary>Where the connection stands.</summary>
    [ObservableProperty]
    public partial ConnectionState State { get; private set; }

    /// <summary>What the state view says beyond its heading: the Host's refusal, or why the connection ended.</summary>
    [ObservableProperty]
    public partial string? Detail { get; private set; }

    /// <summary>The Host's status as last read: when the connection was opened, and again after a journal's error.</summary>
    [ObservableProperty]
    public partial HostStatusBody? Status { get; private set; }

    /// <summary>The banner while the Host cannot save; null while its journal writes (audit J1, J4).</summary>
    [ObservableProperty]
    public partial JournalBanner? Journal { get; private set; }

    /// <summary>How many attempts to connect again have failed since the Host went away; 0 while connected.</summary>
    [ObservableProperty]
    public partial int ReconnectFailures { get; private set; }

    /// <summary>The session the user selected, if any.</summary>
    [ObservableProperty]
    public partial SessionItem? SelectedSession { get; set; }

    /// <summary>What the Host answered to the shell's own requests that the views do not show elsewhere; null when nothing.</summary>
    [ObservableProperty]
    public partial string? Notice { get; private set; }

    /// <summary>
    /// Whether the list is being made the Host's. A list control drops its selection when the selected row is replaced by
    /// what the Host reports now; that is not the user's choice, and the view ignores it while this is true.
    /// </summary>
    public bool IsReplacing { get; private set; }

    /// <summary>The selected session's conversation; null when no session is selected (plan revision 73, C13).</summary>
    [ObservableProperty]
    public partial ConversationViewModel? Conversation { get; private set; }

    /// <summary>The selected session's goal, todo list and notes; null when no session is selected (C23).</summary>
    [ObservableProperty]
    public partial TaskPane.TaskViewModel? TaskPane { get; private set; }

    /// <summary>The Workspaces page of this connection (C30); null until connected.</summary>
    [ObservableProperty]
    public partial Pages.WorkspacesViewModel? WorkspacesPage { get; private set; }

    /// <summary>The policy's mode for the Settings page (C30); null until connected.</summary>
    [ObservableProperty]
    public partial Pages.ModeViewModel? ModePage { get; private set; }

    /// <summary>The Models page of this connection (C31); null until connected.</summary>
    [ObservableProperty]
    public partial Pages.ModelsViewModel? ModelsPage { get; private set; }

    /// <summary>Settings' Host-backed pages of this connection (local models, backends, usage and the rest); null until connected.</summary>
    [ObservableProperty]
    public partial Pages.SettingsHost? Settings { get; private set; }

    /// <inheritdoc />
    bool IShellLinkOwner.IsReconnecting => State == ConnectionState.Reconnecting;

    /// <summary>
    /// The workspaces the Host has granted, read when a new session is asked for (C16): a new session needs one, and
    /// only an owner can grant one.
    /// </summary>
    public async Task<IReadOnlyList<WorkspaceItem>> WorkspacesAsync(CancellationToken cancellationToken)
    {
        if (_link.Connection is not { } connection)
        {
            return [];
        }

        (IReadOnlyList<WorkspaceItem> workspaces, string? notice) = await SessionStarts.WorkspacesAsync(connection, cancellationToken).ConfigureAwait(false);
        _ui.Post(() => Notice = notice);
        return workspaces;
    }

    /// <summary>
    /// Starts a session in <paramref name="workspaceId"/>, or a chat with no folder when null, and selects it once the Host lists it (C16);
    /// when one there has no message yet, that one is opened again instead (<see cref="BlankSessions"/>). Its id, or null when refused.
    /// </summary>
    public async Task<string?> NewSessionAsync(string? workspaceId, CancellationToken cancellationToken)
    {
        if (BlankSessions.Reusable(Sessions, workspaceId, SelectedSession?.SessionId) is { } blank)
        {
            _ui.Post(() =>
            {
                SelectedSession = blank;
                Notice = null;
            });
            return blank.SessionId;
        }

        if (_link.Connection is not { } connection)
        {
            return null;
        }

        (string? id, IReadOnlyList<SessionItem> sessions, string? notice) = await SessionStarts.CreateAsync(connection, workspaceId, cancellationToken).ConfigureAwait(false);
        _ui.Post(() =>
        {
            if (id is not null)
            {
                Replace(sessions);
                SelectedSession = Sessions.FirstOrDefault(session => string.Equals(session.SessionId, id, StringComparison.Ordinal)) ?? SelectedSession;
            }

            Notice = notice;
        });
        return id;
    }

    /// <summary>
    /// Closes <paramref name="sessionId"/> through <c>session.close</c>: it keeps its history and takes no more messages. The list
    /// follows; a refusal is said in <see cref="Notice"/>.
    /// </summary>
    public async Task CloseSessionAsync(string sessionId, CancellationToken cancellationToken)
    {
        if (_link.Connection is not { } connection)
        {
            return;
        }

        if (await SessionStarts.CloseAsync(connection, sessionId, cancellationToken).ConfigureAwait(false) is { } refused)
        {
            _ui.Post(() => Notice = refused);
            return;
        }

        _link.Refresh();
    }

    /// <summary>
    /// Connects to the Host, starting it first when <paramref name="startHost"/> is set and none serves the pipe; then
    /// subscribes and lists the sessions. The desktop asks for the automation role until the owner rule knows it (C4). While the
    /// shell reconnects, the list it shows stays until the Host answers.
    /// </summary>
    public async Task ConnectAsync(bool startHost, CancellationToken cancellationToken)
    {
        bool keep = State == ConnectionState.Reconnecting;
        if (!keep)
        {
            Show(ConnectionState.Connecting, detail: null);
        }

        _ = await _link.OpenAsync(startHost, keep, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>Reads the Host's status again, for what it says of its journal (audit J1, J4); nothing when not connected.</summary>
    public Task RefreshStatusAsync(CancellationToken cancellationToken) => RefreshStatusAsync(afterError: false, cancellationToken);

    public async ValueTask DisposeAsync()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        if (Conversation is { } conversation)
        {
            await conversation.DisposeAsync().ConfigureAwait(false);
        }

        if (TaskPane is { } pane)
        {
            await pane.DisposeAsync().ConfigureAwait(false);
        }

        await _link.DisposeAsync().ConfigureAwait(false);
    }

    /// <inheritdoc />
    ValueTask IShellLinkOwner.OnEventAsync(Envelope envelope)
    {
        if (HostReads.AsksForTheList(envelope))
        {
            _link.Refresh();
        }

        Conversation?.OnEvent(envelope);
        TaskPane?.OnEvent(envelope);
        Approvals.OnEvent(envelope);
        Preview.OnEvent(envelope);
        Notices.OnEvent(envelope);
        Care.OnEvent(envelope);
        Settings?.OnEvent(envelope);
        if (WorkspacesPage is { } workspaces && HostReads.WorkspaceEvent(envelope))
        {
            _ = workspaces.LoadAsync(_link.Life).ContinueWith(static read => read.Exception, CancellationToken.None, TaskContinuationOptions.OnlyOnFaulted, TaskScheduler.Default);
        }

        if (HostReads.JournalRecovered(envelope))
        {
            _ = RefreshStatusAsync(afterError: false, _link.Life);
        }

        if (HostReads.TurnEnded(envelope))
        {
            // A turn may have written mockups: the offer to open their board is counted again (plan revision 177).
            _ = Preview.RefreshOfferAsync(Conversation?.SessionId, _link.Life);
        }

        return ValueTask.CompletedTask;
    }

    /// <inheritdoc />
    void IShellLinkOwner.Refused(string code)
    {
        // A request the Host refused because its journal does not write: the banner is read again (audit J1, J4).
        if (HostReads.JournalCodes.Contains(code, StringComparer.Ordinal))
        {
            _ = RefreshStatusAsync(afterError: true, _link.Life);
        }
    }

    /// <inheritdoc />
    void IShellLinkOwner.Opened(ShellOpening opening, bool keep)
    {
        Approvals.Use(opening.Connection);
        Preview.Use(opening.Connection);
        _ui.Post(() =>
        {
            Status = opening.Connection.Status;
            Journal = JournalBanner.Of(opening.Connection.Status);
            WorkspacesPage = opening.Workspaces;
            ModePage = opening.Mode;
            ModelsPage = opening.Models;
            Settings = Pages.SettingsHost.Of(opening.Connection, _ui);
            Replace(opening.Sessions);
            State = ConnectionState.Connected;
            Detail = null;
            ReconnectFailures = 0;
            if (keep && SelectedSession is { } selected)
            {
                // The views of the session open still hold the connection that ended: they are opened again on this one.
                Open(selected, opening.Connection, reopened: true);
            }
        });
    }

    /// <inheritdoc />
    void IShellLinkOwner.Failed(bool keep, ConnectionState state, string? detail)
    {
        if (keep)
        {
            _ui.Post(() => ReconnectFailures++);
        }
        else
        {
            Show(state, detail);
        }
    }

    /// <inheritdoc />
    void IShellLinkOwner.Lost()
    {
        Approvals.Lost();
        Preview.Lost();
        _ui.Post(() =>
        {
            State = ConnectionState.Reconnecting;
            Detail = "The connection to the background service ended. Connecting again…";
            ReconnectFailures = 0;
        });
    }

    /// <inheritdoc />
    void IShellLinkOwner.Listed(IReadOnlyList<SessionItem> sessions) => _ui.Post(() =>
    {
        Replace(sessions);
        // A supervised native Preview desktop has no human selection to preserve.
        // Keep the session with the live turn on screen, so its WebView2 pane is
        // laid out before that turn asks Preview for a native picture. The flag
        // is never on for the user's own default data directory, so the
        // person's own desktop keeps the selected conversation unchanged.
        if (HeadlessNativeOwner && Sessions.LastOrDefault(static session => session.IsRunning) is { } running)
        {
            SelectedSession = running;
        }
    });

    /// <summary>Reads the status again and shows what it says of the journal; nothing when the connection ended meanwhile.</summary>
    private async Task RefreshStatusAsync(bool afterError, CancellationToken cancellationToken)
    {
        if (await _link.StatusAsync(afterError, cancellationToken).ConfigureAwait(false) is { } status)
        {
            _ui.Post(() =>
            {
                Status = status;
                Journal = JournalBanner.Of(status);
            });
        }
    }

    /// <summary>A new selection opens its session's conversation; the same session, refreshed, keeps the one open.</summary>
    partial void OnSelectedSessionChanged(SessionItem? value)
    {
        // Exactly one row reads as open: this session's, or none while it is not listed.
        Groups.Open(value?.SessionId);
        if (string.Equals(value?.SessionId, Conversation?.SessionId, StringComparison.Ordinal))
        {
            return;
        }

        Open(value, _link.Connection, reopened: false);
    }

    /// <summary>Lets the open session's views go, and opens those of <paramref name="session"/> on <paramref name="connection"/>.</summary>
    private void Open(SessionItem? session, HostConnection? connection, bool reopened)
    {
        (ConversationViewModel? previous, TaskPane.TaskViewModel? closing) = (Conversation, TaskPane);
        (Conversation, TaskPane) = (null, null);
        SessionViews.Release(previous, closing);
        Preview.Select(session?.SessionId);
        _ = Preview.RefreshOfferAsync(session?.SessionId, _link.Life);
        if (session is not null && connection is not null)
        {
            var conversation = new ConversationViewModel(connection, _ui, session.SessionId);
            SessionViews.Prepare(conversation, Thoughts, Preview.Mockup, _link.Life);
            SessionViews.Follow(conversation, Preview.Tabs);
            Conversation = conversation;
            TaskPane = new TaskPane.TaskViewModel(connection, _ui, session.SessionId);
            _ = SessionViews.LoadAsync(conversation, reopened ? () => _ui.Post(() => Reopened?.Invoke(this, EventArgs.Empty)) : null, _link.Life);
            if (session.IsPaused)
            {
                // Paused because the app or the background service closed: opening it continues it, with no question.
                _ = Care.ResumeAsync(session.SessionId).ContinueWith(static resumed => resumed.Exception, CancellationToken.None, TaskContinuationOptions.OnlyOnFaulted, TaskScheduler.Default);
            }
        }
    }

    private void Replace(IReadOnlyList<SessionItem> sessions)
    {
        IsReplacing = true;
        try
        {
            SessionRows.Reconcile(Sessions, sessions);
            Groups.Reconcile(Sessions, _time.GetUtcNow());
        }
        finally
        {
            IsReplacing = false;
        }

        // The selected session in what the Host reports now; the same facts in a new object change nothing (value equality).
        string? selected = SelectedSession?.SessionId;
        SelectedSession = Sessions.FirstOrDefault(session => string.Equals(session.SessionId, selected, StringComparison.Ordinal));
    }

    // AG1-dev's headless-owner switch, never for the user's own default data directory: decided once, as the Host decides it.
    private static readonly bool HeadlessNativeOwner = Ag1.Hosting.DevSwitch.InEnvironment(HostEnvironment.DevHeadlessOwnerVariable, Environment.GetEnvironmentVariable, Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData));

    /// <summary>
    /// Selects the session a supervised native Preview request belongs to before its page opens. This is deliberately in the shell rather
    /// than an automation layer: a headless owner has no person whose selection can be displaced, and WebView2 needs a real session view
    /// to be arranged before its first compositor capture. The ordinary desktop never assigns this hook.
    /// </summary>
    /// <summary>Whether a turn of <paramref name="sessionId"/> runs, as the Host lists it: what keeps a page nobody sees (2026-12-12).</summary>
    private async Task<bool> TurnRunningAsync(string sessionId, CancellationToken cancellationToken)
    {
        if (_link.Connection is not { } connection)
        {
            return true;
        }

        IReadOnlyList<SessionItem> listed = await HostReads.SessionsAsync(connection, cancellationToken).ConfigureAwait(false);
        return listed.FirstOrDefault(session => string.Equals(session.SessionId, sessionId, StringComparison.Ordinal)) is { IsRunning: true };
    }

    private async Task PreparePreviewSessionAsync(string sessionId, CancellationToken cancellationToken)
    {
        if (_link.Connection is not { } connection)
        {
            return;
        }

        IReadOnlyList<SessionItem> listed = await HostReads.SessionsAsync(connection, cancellationToken).ConfigureAwait(false);
        var prepared = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        _ui.Post(() =>
        {
            try
            {
                Replace(listed);
                SelectedSession = Sessions.FirstOrDefault(session => string.Equals(session.SessionId, sessionId, StringComparison.Ordinal));
                prepared.TrySetResult();
            }
            catch (InvalidOperationException failure)
            {
                prepared.TrySetException(failure);
            }
        });
        await prepared.Task.WaitAsync(cancellationToken).ConfigureAwait(true);
    }

    private void Show(ConnectionState state, string? detail) => _ui.Post(() =>
    {
        State = state;
        Detail = detail;
        if (state is not ConnectionState.Connected and not ConnectionState.Reconnecting)
        {
            Sessions.Clear();
            Groups.Reconcile([], _time.GetUtcNow());
            SelectedSession = null;
        }
    });
}
