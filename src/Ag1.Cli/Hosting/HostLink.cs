using System.Threading.Channels;
using Ag1.Contracts.Ipc;
using Ag1.Domain.Ids;
using Ag1.Domain.Ports;

namespace Ag1.Cli.Hosting;

/// <summary>
/// A connection to the Host. Events are queued for the command to take when it is ready for them; when the
/// queue is full the connection is not read further, so a client that falls behind slows its own stream down
/// and nothing else.
/// </summary>
internal sealed class HostLink : IAsyncDisposable
{
    private const int EventCapacity = 4_096;

    private readonly Channel<Envelope> _events = Channel.CreateBounded<Envelope>(new BoundedChannelOptions(EventCapacity) { SingleReader = true, SingleWriter = true });
    private readonly System.Collections.Concurrent.ConcurrentDictionary<ApprovalId, string> _closed = new();
    private readonly Lock _watchersGate = new();
    private readonly List<Action<ApprovalClosedBody>> _closedWatchers = [];
    private RpcClient? _rpc;

    private HostLink(HostStatusBody status) => Status = status;

    /// <summary>What the Host said about itself and about this connection when it was opened.</summary>
    public HostStatusBody Status { get; private set; }

    /// <summary>Whether the Host accepted this client as an owner: it may approve, grant, revoke and change the policy.</summary>
    public bool IsOwner => string.Equals(Status.Role, IpcProtocol.OwnerRole, StringComparison.Ordinal);

    /// <summary>The events the Host has sent and the command has not taken yet.</summary>
    public ChannelReader<Envelope> Events => _events.Reader;

    /// <summary>Connects; null when the Host is not running and was not to be started, or could not be started.</summary>
    public static async Task<HostLink?> OpenAsync(CliContext context, bool start, CancellationToken cancellationToken)
    {
        if (await context.Connector.ConnectAsync(start, cancellationToken).ConfigureAwait(false) is not { } stream)
        {
            return null;
        }

        // A client asks only when a person can answer at its console, or with AG1-dev's headless-owner switch, which is on only
        // for a Host that serves a data directory other than the user's own default one (Program.HeadlessOwner); the Host still
        // verifies the installed binary, process and Windows session, and applies the same rule itself.
        string role = context.Terminal.IsInteractive || context.HeadlessOwner ? IpcProtocol.OwnerRole : IpcProtocol.AutomationRole;
        var link = new HostLink(new HostStatusBody(string.Empty, 0, IpcProtocol.AutomationRole, 0, 0, 0, Offline: false));
        try
        {
            link._rpc = await RpcClient.ConnectAsync(stream, role, context.BuildId, new CryptoRandomSource(), link.QueueAsync, cancellationToken).ConfigureAwait(false);
            link.Status = await link.CallAsync<EmptyBody, HostStatusBody>(UiMethods.HostStatus, new EmptyBody(), cancellationToken).ConfigureAwait(false);
        }
        catch
        {
            await link.DisposeAsync().ConfigureAwait(false);
            throw;
        }

        return link;
    }

    /// <summary>Sends a request and returns the body of its response.</summary>
    /// <exception cref="HostCallException">The Host answered with an error, or the connection ended.</exception>
    public Task<TResponse> CallAsync<TRequest, TResponse>(string method, TRequest body, CancellationToken cancellationToken)
        where TRequest : class
        where TResponse : class =>
        _rpc!.CallAsync<TRequest, TResponse>(method, body, cancellationToken);

    public async ValueTask DisposeAsync()
    {
        _events.Writer.TryComplete();
        if (_rpc is { } rpc)
        {
            await rpc.DisposeAsync().ConfigureAwait(false);
        }
    }

    /// <summary>Calls <paramref name="watcher"/> from the connection whenever the Host closes a question, until disposed (revision 19, S-P3-24).</summary>
    public IDisposable WatchClosedApprovals(Action<ApprovalClosedBody> watcher)
    {
        lock (_watchersGate)
        {
            _closedWatchers.Add(watcher);
        }

        return new Unwatch(this, watcher);
    }

    /// <summary>Why the Host closed the question of <paramref name="approvalId"/>; null while it has not.</summary>
    public string? ClosedReason(ApprovalId approvalId) => _closed.TryGetValue(approvalId, out string? reason) ? reason : null;

    private async ValueTask QueueAsync(Envelope envelope)
    {
        if (string.Equals(envelope.Method, UiMethods.ApprovalClosed, StringComparison.Ordinal))
        {
            ApprovalClosedBody closed = IpcBody.Decode<ApprovalClosedBody>(envelope.Body);
            _closed[closed.ApprovalId] = closed.Reason ?? "cancelled";
            Action<ApprovalClosedBody>[] watchers;
            lock (_watchersGate)
            {
                watchers = [.. _closedWatchers];
            }

            foreach (Action<ApprovalClosedBody> watcher in watchers)
            {
                watcher(closed);
            }
        }

        try
        {
            await _events.Writer.WriteAsync(envelope).ConfigureAwait(false);
        }
        catch (ChannelClosedException)
        {
            // The command has finished; what still arrives is for nobody.
        }
    }

    private sealed class Unwatch(HostLink link, Action<ApprovalClosedBody> watcher) : IDisposable
    {
        public void Dispose()
        {
            lock (link._watchersGate)
            {
                link._closedWatchers.Remove(watcher);
            }
        }
    }
}
