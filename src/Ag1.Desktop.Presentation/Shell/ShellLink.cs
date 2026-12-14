using System.Threading.Channels;
using Ag1.Contracts.Ipc;
using Ag1.Desktop.Presentation.Hosting;

namespace Ag1.Desktop.Presentation.Shell;

/// <summary>
/// The shell's connection to the Host (P6.4 contracts 1 to 3; audit D16), moved out of the shell's view model: it opens one,
/// subscribes once, reads the sessions and the pages, and asks for the list again through one queued refresh, so that no event is
/// handled by calling the Host from inside the event. When the connection ends without being asked to, it connects again after a
/// growing wait (<see cref="ReconnectPolicy"/>) for as long as the shell waits for it. One attempt at a time.
/// </summary>
internal sealed class ShellLink : IAsyncDisposable
{
    private readonly IHostConnector _connector;
    private readonly IUiDispatcher _ui;
    private readonly string _buildId;
    private readonly TimeProvider _time;
    private readonly IShellLinkOwner _owner;
    private readonly CancellationTokenSource _life = new();
    private readonly SemaphoreSlim _opening = new(1, 1);
    private readonly Channel<bool> _refreshes = Channel.CreateBounded<bool>(new BoundedChannelOptions(1) { FullMode = BoundedChannelFullMode.DropWrite, SingleReader = true });
    private HostConnection? _connection;
    private CancellationTokenSource? _refreshStop;
    private Task _refreshing = Task.CompletedTask;
    private Task _reconnecting = Task.CompletedTask;

    public ShellLink(IHostConnector connector, IUiDispatcher ui, string buildId, TimeProvider time, IShellLinkOwner owner)
    {
        _connector = connector;
        _ui = ui;
        _buildId = buildId;
        _time = time;
        _owner = owner;
    }

    /// <summary>The open connection; null while there is none.</summary>
    public HostConnection? Connection => _connection;

    /// <summary>Ends with the shell.</summary>
    public CancellationToken Life => _life.Token;

    /// <summary>Asks for the list again, once however often it is asked before the Host answers.</summary>
    public void Refresh() => _refreshes.Writer.TryWrite(true);

    /// <summary>
    /// Opens a connection and reads it; true when it did. <paramref name="keep"/>: the shell reconnects, so a failure leaves what it
    /// shows as it is.
    /// </summary>
    public async Task<bool> OpenAsync(bool startHost, bool keep, CancellationToken cancellationToken)
    {
        await _opening.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            await CloseAsync().ConfigureAwait(false);
            Stream? stream;
            try
            {
                stream = await _connector.ConnectAsync(startHost, cancellationToken).ConfigureAwait(false);
            }
            catch (Exception refused) when (refused is UnauthorizedAccessException or IOException or TimeoutException)
            {
                _owner.Failed(keep, ConnectionState.Failed, "The background service refused this Windows user: " + refused.Message);
                return false;
            }
            catch (HostIdentityException impostor)
            {
                // Not the installed Host: nothing was sent to it (audit 2026-12-02, P2).
                _owner.Failed(keep, ConnectionState.Failed, impostor.Message);
                return false;
            }
            catch (HostStartException notStarted)
            {
                // What the Host said when it stopped, or where its log is (P4).
                _owner.Failed(keep, ConnectionState.HostNotRunning, notStarted.Message);
                return false;
            }

            if (stream is null)
            {
                _owner.Failed(keep, ConnectionState.HostNotRunning, startHost ? "The background service did not start. Its executable is ag1s-host.exe, beside this app." : null);
                return false;
            }

            try
            {
                HostConnection connection = await HostConnection.OpenAsync(stream, IpcProtocol.OwnerRole, _buildId, _owner.OnEventAsync, cancellationToken).ConfigureAwait(false);
                _connection = connection;
                connection.Refused = _owner.Refused;
                await connection.CallAsync<SubscribeBody, SubscribedBody>(UiMethods.EventsSubscribe, new SubscribeBody(FromSeq: 0), cancellationToken).ConfigureAwait(false);
                IReadOnlyList<SessionItem> sessions = await HostReads.SessionsAsync(connection, cancellationToken).ConfigureAwait(false);

                // The pages are read once now, so that one opened at once shows what the Host lists (C30).
                var workspaces = new Pages.WorkspacesViewModel(connection, _ui);
                var mode = new Pages.ModeViewModel(connection, _ui);
                var models = new Pages.ModelsViewModel(connection, _ui);
                await workspaces.LoadAsync(cancellationToken).ConfigureAwait(false);
                await mode.LoadAsync(cancellationToken).ConfigureAwait(false);
                await models.LoadAsync(cancellationToken).ConfigureAwait(false);
                _owner.Opened(new ShellOpening(connection, sessions, workspaces, mode, models), keep);
                _refreshStop = CancellationTokenSource.CreateLinkedTokenSource(_life.Token);
                _refreshing = RefreshLoopAsync(connection, _refreshStop.Token);
                _ = connection.Completion.ContinueWith(_ => Ended(connection), CancellationToken.None, TaskContinuationOptions.ExecuteSynchronously, TaskScheduler.Default);
                return true;
            }
            catch (Exception failed) when (failed is HostCallException or IOException or FrameProtocolException)
            {
                await CloseAsync().ConfigureAwait(false);
                _owner.Failed(keep, ConnectionState.Failed, failed.Message);
                return false;
            }
        }
        finally
        {
            _opening.Release();
        }
    }

    /// <summary>
    /// The Host's status now; null when there is no connection or it ended meanwhile. After a journal's error
    /// (<paramref name="afterError"/>) a status that still says the journal writes is read once more a second later, as the Host
    /// may answer the request before it has taken in its writer's fault (audit J1, J4).
    /// </summary>
    public async Task<HostStatusBody?> StatusAsync(bool afterError, CancellationToken cancellationToken)
    {
        if (_connection is not { } connection)
        {
            return null;
        }

        try
        {
            HostStatusBody status = await HostReads.StatusAsync(connection, cancellationToken).ConfigureAwait(false);
            if (afterError && status.JournalState is null)
            {
                await Task.Delay(TimeSpan.FromSeconds(1), _time, cancellationToken).ConfigureAwait(false);
                status = await HostReads.StatusAsync(connection, cancellationToken).ConfigureAwait(false);
            }

            return status;
        }
        catch (Exception ended) when (ended is HostCallException or IOException or ObjectDisposedException or OperationCanceledException)
        {
            return null;
        }
    }

    public async ValueTask DisposeAsync()
    {
        await _life.CancelAsync().ConfigureAwait(false);
        await CloseAsync().ConfigureAwait(false);
        _refreshStop?.Dispose();
        try
        {
            await _reconnecting.ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            // The shell closed while it waited to connect again.
        }

        _opening.Dispose();
        _life.Dispose();
    }

    /// <summary>The connection ended: unless the link ended it, the owner keeps what it shows and the link connects again.</summary>
    private void Ended(HostConnection connection)
    {
        if (!ReferenceEquals(_connection, connection) || _life.IsCancellationRequested)
        {
            return;
        }

        _owner.Lost();
        _reconnecting = ReconnectAsync(_life.Token);
    }

    /// <summary>Connects again, after a growing wait, until the Host answers, the user connects by hand, or the shell closes.</summary>
    private async Task ReconnectAsync(CancellationToken cancellationToken)
    {
        for (int attempt = 0; !cancellationToken.IsCancellationRequested; attempt++)
        {
            await Task.Delay(ReconnectPolicy.Delay(attempt), _time, cancellationToken).ConfigureAwait(false);
            if (!_owner.IsReconnecting || _connection is { Completion.IsCompleted: false })
            {
                return;
            }

            if (await OpenAsync(startHost: false, keep: true, cancellationToken).ConfigureAwait(false))
            {
                return;
            }
        }
    }

    private async Task RefreshLoopAsync(HostConnection connection, CancellationToken cancellationToken)
    {
        try
        {
            while (await _refreshes.Reader.WaitToReadAsync(cancellationToken).ConfigureAwait(false))
            {
                _refreshes.Reader.TryRead(out _);
                _owner.Listed(await HostReads.SessionsAsync(connection, cancellationToken).ConfigureAwait(false));
            }
        }
        catch (Exception ended) when (ended is OperationCanceledException or HostCallException or IOException or ObjectDisposedException)
        {
            // The connection ended or the shell closed; Ended says which.
        }
    }

    private async Task CloseAsync()
    {
        if (_connection is not { } connection)
        {
            return;
        }

        _connection = null;
        connection.Refused = null;
        await connection.DisposeAsync().ConfigureAwait(false);

        // The refresh loop waits for the next refresh; it ends with its connection, not only with the shell.
        if (_refreshStop is { } stop)
        {
            _refreshStop = null;
            await stop.CancelAsync().ConfigureAwait(false);
            stop.Dispose();
        }

        try
        {
            await _refreshing.ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            // The loop ends with its connection.
        }
    }
}
