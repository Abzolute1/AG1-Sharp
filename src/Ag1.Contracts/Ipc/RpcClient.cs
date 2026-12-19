using System.Collections.Concurrent;
using Ag1.Domain.Ports;

namespace Ag1.Contracts.Ipc;

/// <summary>
/// A client's end of the UI channel (design spec §7.5): the handshake, requests with their responses, and
/// the events the Host sends in between. One task reads; events are handed to the handler one at a time, in the
/// order they arrived, and the next frame is read only when the handler has returned.
/// </summary>
public sealed class RpcClient : IAsyncDisposable
{
    private readonly FrameChannel _channel;
    private readonly Func<Envelope, ValueTask> _onEvent;
    private readonly ConcurrentDictionary<ulong, TaskCompletionSource<Envelope>> _pending = new();
    private readonly CancellationTokenSource _closing = new();
    private Task _reading = Task.CompletedTask;
    private long _nextId;
    private int _disposed;
    private int _ended;

    private RpcClient(FrameChannel channel, Func<Envelope, ValueTask> onEvent)
    {
        _channel = channel;
        _onEvent = onEvent;
    }

    /// <summary>Completes when the connection has ended.</summary>
    public Task Completion => _reading;

    /// <summary>Completes the handshake on a connected stream and starts reading.</summary>
    /// <param name="stream">The connected pipe; the client owns it from here on.</param>
    /// <param name="role">The role to ask for; the Host may give less.</param>
    /// <param name="buildId">The client's build.</param>
    /// <param name="random">The source of the handshake nonce.</param>
    /// <param name="onEvent">Called with every event envelope.</param>
    /// <param name="cancellationToken">Cancels the handshake.</param>
    /// <exception cref="HostCallException">What answered is not a Host of this protocol.</exception>
    public static async Task<RpcClient> ConnectAsync(Stream stream, string role, string buildId, IRandomSource random, Func<Envelope, ValueTask> onEvent, CancellationToken cancellationToken)
    {
        var client = new RpcClient(new FrameChannel(stream, stream), onEvent);
        try
        {
            await client._channel.WriteAsync(Handshake.CreateHello(0, role, buildId, random), cancellationToken).ConfigureAwait(false);
            Envelope hello = await client._channel.ReadAsync(cancellationToken).ConfigureAwait(false) ?? throw new HostCallException("The Host closed the connection during the handshake.");
            Envelope ack = await client._channel.ReadAsync(cancellationToken).ConfigureAwait(false) ?? throw new HostCallException("The Host closed the connection during the handshake.");
            if (!string.Equals(Handshake.ReadHello(hello).Role, IpcProtocol.HostRole, StringComparison.Ordinal) || Handshake.ReadHelloAck(ack).Version != IpcProtocol.Version)
            {
                throw new HostCallException("What answered on the pipe is not an AG1 Sharp Host of this protocol version.");
            }
        }
        catch (Exception failed)
        {
            await client.DisposeAsync().ConfigureAwait(false);
            throw failed is FrameProtocolException or IOException ? new HostCallException("The handshake with the Host failed.", failed) : failed;
        }

        client._reading = Task.Run(client.ReadAsync, CancellationToken.None);
        return client;
    }

    /// <summary>Sends a request and returns the body of its response. Cancelling tells the Host to cancel the request and still waits for its answer.</summary>
    /// <exception cref="HostCallException">The Host answered with an error, or the connection ended first.</exception>
    public async Task<TResponse> CallAsync<TRequest, TResponse>(string method, TRequest body, CancellationToken cancellationToken)
        where TRequest : class
        where TResponse : class
    {
        ulong id = (ulong)Interlocked.Increment(ref _nextId);
        var answer = new TaskCompletionSource<Envelope>(TaskCreationOptions.RunContinuationsAsynchronously);
        _pending[id] = answer;
        try
        {
            if (Volatile.Read(ref _ended) != 0 || Volatile.Read(ref _disposed) != 0)
            {
                throw new HostCallException("The connection to the Host has ended.");
            }

            await SendAsync(new Envelope(EnvelopeKind.Request, id, method, IpcBody.Encode(body))).ConfigureAwait(false);
            await using CancellationTokenRegistration cancelled = cancellationToken.Register(() => _ = SendAsync(new Envelope(EnvelopeKind.Cancel, id)));
            Envelope response = await answer.Task.ConfigureAwait(false);
            if (response.Kind == EnvelopeKind.Error)
            {
                ErrorBody error = IpcBody.Decode<ErrorBody>(response.Body);
                throw new HostCallException(error.Code, error.Message);
            }

            return IpcBody.Decode<TResponse>(response.Body);
        }
        finally
        {
            _pending.TryRemove(id, out _);
        }
    }

    /// <summary>Closes the connection. Requests that are still waiting end with an error.</summary>
    public async ValueTask DisposeAsync()
    {
        if (Interlocked.Exchange(ref _disposed, 1) != 0)
        {
            return;
        }

        try
        {
            await _closing.CancelAsync().ConfigureAwait(false);
            await _channel.DisposeAsync().ConfigureAwait(false);
            await _reading.ConfigureAwait(false);
        }
        finally
        {
            _closing.Dispose();
        }
    }

    private async Task SendAsync(Envelope envelope)
    {
        try
        {
            await _channel.WriteAsync(envelope, CancellationToken.None).ConfigureAwait(false);
        }
        catch (Exception gone) when (gone is IOException or ObjectDisposedException)
        {
            // The read loop notices the same loss and fails every waiting request.
        }
    }

    private async Task ReadAsync()
    {
        string ending = "The connection to the Host ended.";
        try
        {
            while (await _channel.ReadAsync(_closing.Token).ConfigureAwait(false) is { } envelope)
            {
                if (envelope.Kind == EnvelopeKind.Event)
                {
                    await _onEvent(envelope).ConfigureAwait(false);
                }
                else if (_pending.TryGetValue(envelope.Id, out TaskCompletionSource<Envelope>? answer))
                {
                    answer.TrySetResult(envelope);
                }
                else if (envelope.Kind == EnvelopeKind.Error)
                {
                    // An error that answers no request: the Host is closing the connection and says why.
                    ending = IpcBody.Decode<ErrorBody>(envelope.Body).Message;
                }
            }
        }
        catch (Exception gone) when (gone is IOException or ObjectDisposedException or OperationCanceledException or FrameProtocolException)
        {
            // Reported to everyone who is waiting, below.
        }
        finally
        {
            // Publish the end before taking the snapshot. A racing call either appears in it
            // or sees the end after registering. A fault in an event handler still reaches
            // Completion, but can no longer leave other callers waiting for a reply.
            Volatile.Write(ref _ended, 1);
            foreach (TaskCompletionSource<Envelope> answer in _pending.Values)
            {
                answer.TrySetException(new HostCallException(ending));
            }
        }
    }
}
