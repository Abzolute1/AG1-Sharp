using System.IO.Pipes;
using Ag1.Contracts.Ipc;
using Ag1.Domain.Errors;
using Ag1.Domain.Ports;
using Ag1.Host.Events;
using Ag1.Host.Logging;
using Ag1.Host.Sessions;
using Ag1.Security.Windows.Ipc;

namespace Ag1.Host.Pipes;

/// <summary>
/// The Host's end of the UI pipe (design spec ADR-03, §7.5): accepts connections on a pipe only the current
/// user can open, completes the handshake, decides each client's role, and serves it.
/// </summary>
internal sealed class PipeServer : IAsyncDisposable
{
    private const int MaxConnections = 64;

    /// <summary>The largest frame a client may send before the handshake: a hello is a few hundred bytes (audit P14).</summary>
    private const int MaxHelloBytes = 64 * 1024;

    private readonly HostOptions _options;
    private readonly IClientVerifier _verifier;
    private readonly RequestRouter _router;
    private readonly SessionDirectory _sessions;
    private readonly EventHub _hub;
    private readonly IJournalReader _reader;
    private readonly IRandomSource _random;
    private readonly TimeProvider _time;
    private readonly HostLog _log;
    private readonly CancellationTokenSource _stopping = new();
    private readonly Lock _gate = new();
    private readonly List<Task> _serving = [];
    private NamedPipeServerStream? _listening;
    private Task _accepting = Task.CompletedTask;
    private int _connections;

    public PipeServer(HostOptions options, IClientVerifier verifier, RequestRouter router, SessionDirectory sessions, EventHub hub, IJournalReader reader, IRandomSource random, TimeProvider time, HostLog? log = null)
    {
        _log = log ?? HostLog.None;
        _options = options;
        _verifier = verifier;
        _router = router;
        _sessions = sessions;
        _hub = hub;
        _reader = reader;
        _random = random;
        _time = time;
    }

    /// <summary>Creates the pipe and begins to accept clients.</summary>
    /// <exception cref="Ag1Exception"><see cref="ErrorCodes.HostAlreadyRunning"/>: another process serves the pipe.</exception>
    public void Start()
    {
        try
        {
            _listening = UserPipe.CreateServer(_options.PipeName, firstInstance: true);
        }
        catch (IOException taken)
        {
            throw new Ag1Exception(ErrorCodes.HostAlreadyRunning, "Another AG1 Sharp Host is already serving this user and data directory.", taken);
        }

        _accepting = Task.Run(AcceptAsync);
    }

    /// <summary>How many connections hold a slot now, of <see cref="MaxConnections"/>; for a test.</summary>
    internal int Connections => Volatile.Read(ref _connections);

    /// <summary>Stops accepting, ends every connection and waits for them to finish.</summary>
    public async ValueTask DisposeAsync()
    {
        await _stopping.CancelAsync().ConfigureAwait(false);
        await _accepting.ConfigureAwait(false);
        Task[] serving;
        lock (_gate)
        {
            serving = [.. _serving];
        }

        try
        {
            await Task.WhenAll(serving).ConfigureAwait(false);
        }
        catch (Exception failed) when (failed is not OutOfMemoryException)
        {
            // Each connection logs its own failure; stopping goes on, so that the journal is closed (audit P6).
            _log.Warn("pipe", "a connection ended with a failure while the Host stopped", failed);
        }

        _listening?.Dispose();
        _stopping.Dispose();
    }

    private async Task AcceptAsync()
    {
        try
        {
            while (_listening is { } pipe)
            {
                await pipe.WaitForConnectionAsync(_stopping.Token).ConfigureAwait(false);

                // The client's process is captured now, before a word is read (revision 19, S-P3-43).
                ConnectedClient? client = ConnectedClient.Capture(pipe);
                _listening = UserPipe.CreateServer(_options.PipeName, firstInstance: false);
                Task serving = Task.Run(() => ServeAsync(pipe, client));
                lock (_gate)
                {
                    _serving.RemoveAll(static task => task.IsCompleted);
                    _serving.Add(serving);
                }
            }
        }
        catch (Exception stopped) when (stopped is OperationCanceledException or ObjectDisposedException)
        {
            // The Host is stopping.
        }
        catch (IOException failed)
        {
            // A new instance of the pipe could not be made: no client can connect from now on, which the log says (P4).
            if (!_stopping.IsCancellationRequested)
            {
                _log.Error("pipe", "the Host stopped accepting clients", failed);
            }
        }
    }

    private async Task ServeAsync(NamedPipeServerStream pipe, ConnectedClient? client)
    {
        // The slot is taken first and given back in a finally: whatever fails below, a connection never keeps one for good (audit P6).
        bool admitted = Interlocked.Increment(ref _connections) <= MaxConnections;
        int process = client?.ProcessId ?? 0;
        try
        {
            var channel = new FrameChannel(pipe, pipe);
            await using (channel.ConfigureAwait(false))
            {
                RoleDecision? role;
                using (client)
                {
                    role = admitted ? await GreetAsync(channel, client).ConfigureAwait(false) : null;
                }

                if (role is null)
                {
                    _log.Info("pipe", admitted ? $"process {process} did not complete the handshake" : $"process {process} was turned away: {MaxConnections} connections are open");
                    return;
                }

                _log.Info("pipe", $"process {process} connected as {role.Role}{(role.Reason is { } why ? " (not an owner: " + why + ")" : string.Empty)}");
                await ServeAsync(channel, role, pipe).ConfigureAwait(false);
                _log.Info("pipe", $"process {process} disconnected");
            }
        }
        catch (Exception failed) when (failed is not OutOfMemoryException)
        {
            _log.Error("pipe", $"the connection of process {process} failed", failed);
        }
        finally
        {
            Interlocked.Decrement(ref _connections);
        }
    }

    /// <summary>Serves a connection that completed the handshake; it is detached from every session however it ends.</summary>
    private async Task ServeAsync(FrameChannel channel, RoleDecision role, NamedPipeServerStream pipe)
    {
        var connection = new ClientConnection(channel, role, _router, _hub, _reader, _stopping.Token, _log) { ClientClosed = () => PipeEnd.ClientClosed(pipe) };
        try
        {
            await connection.RunAsync().ConfigureAwait(false);
        }
        finally
        {
            try
            {
                _router.Preview?.Detach(connection);
                _sessions.Owners.Detach(connection);
            }
            finally
            {
                await connection.DisposeAsync().ConfigureAwait(false);
            }
        }
    }

    /// <summary>The handshake (§7.5): the client's hello within five seconds, then the Host's hello and acknowledgement. Null when it fails.</summary>
    private async Task<RoleDecision?> GreetAsync(FrameChannel channel, ConnectedClient? client)
    {
        using var limit = new CancellationTokenSource(IpcProtocol.HelloTimeout, _time);
        using var linked = CancellationTokenSource.CreateLinkedTokenSource(limit.Token, _stopping.Token);
        try
        {
            if (await channel.ReadAsync(MaxHelloBytes, linked.Token).ConfigureAwait(false) is not { } first)
            {
                return null;
            }

            Hello hello = Handshake.ReadHello(first);
            bool known = hello.Role is IpcProtocol.OwnerRole or IpcProtocol.AutomationRole;
            if (!known || Handshake.NegotiateVersion(hello.Versions) is not { } version)
            {
                return null;
            }

            RoleDecision role = _verifier.Decide(hello.Role, client);
            await channel.WriteAsync(Handshake.CreateHello(0, IpcProtocol.HostRole, _options.BuildId, _random), linked.Token).ConfigureAwait(false);
            await channel.WriteAsync(Handshake.CreateHelloAck(0, version, _random), linked.Token).ConfigureAwait(false);
            return role;
        }
        catch (Exception failed) when (failed is FrameProtocolException or IOException or ObjectDisposedException or OperationCanceledException)
        {
            return null;
        }
    }
}
