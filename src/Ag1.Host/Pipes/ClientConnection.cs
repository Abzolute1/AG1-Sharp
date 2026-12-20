using System.Collections.Concurrent;
using System.Runtime.CompilerServices;
using System.Text.Json;
using Ag1.Contracts.Ipc;
using Ag1.Domain.Errors;
using Ag1.Domain.Ports;
using Ag1.Host.Events;
using Ag1.Host.Logging;

namespace Ag1.Host.Pipes;

/// <summary>
/// One UI client (design spec §7.5). Requests are answered concurrently, so that a turn that takes minutes
/// does not keep an approval's answer waiting; a <c>cancel</c> envelope cancels the request it names; and when
/// the client goes away, everything it was waiting for is cancelled with it.
/// </summary>
internal sealed class ClientConnection : IAsyncDisposable
{
    private const int MaxRequestsInFlight = 32;
    internal static Action<int>? StatusPoint { get; set; }

    private static void Observe(Envelope envelope, int point)
    {
        if (envelope.Method is UiMethods.HostStatus)
        {
            StatusPoint?.Invoke(point);
        }
    }


    /// <summary>The request being answered on this flow, and what is to run once its response is written.</summary>
    private static readonly AsyncLocal<StrongBox<Action?>?> Answering = new();

    private readonly FrameChannel _channel;
    private readonly RequestRouter _router;
    private readonly EventHub _hub;
    private readonly IJournalReader _reader;
    private readonly CancellationTokenSource _closing;
    private readonly HostLog _log;
    private readonly ConcurrentDictionary<ulong, CancellationTokenSource> _inFlight = new();
    private readonly Lock _gate = new();
    private readonly List<Task> _answering = [];
    private volatile bool _broken;
    private Subscription? _subscription;

    public ClientConnection(FrameChannel channel, RoleDecision role, RequestRouter router, EventHub hub, IJournalReader reader, CancellationToken stopping, HostLog? log = null)
    {
        _log = log ?? HostLog.None;
        _channel = channel;
        Role = role.Role;
        RoleReason = role.Reason;
        _router = router;
        _hub = hub;
        _reader = reader;
        _closing = CancellationTokenSource.CreateLinkedTokenSource(stopping);
    }

    /// <summary>The role the Host gave this connection.</summary>
    public string Role { get; }

    internal Images.ImageUpload ImageUpload { get; } = new(TimeProvider.System);

    /// <summary>When the client asked for the owner role and did not get it: which condition failed (revision 19).</summary>
    public string? RoleReason { get; }

    /// <summary>Whether this connection may send the owner-only methods and be asked for approvals.</summary>
    public bool IsOwner => string.Equals(Role, IpcProtocol.OwnerRole, StringComparison.Ordinal);

    /// <summary>
    /// Whether the connection is going away, the client gone or the Host stopping: a request cancelled now was not stopped by the
    /// client's own <c>cancel</c> (audit 2026-12-02, P7: a turn outlives its window).
    /// </summary>
    public bool IsClosing => _closing.IsCancellationRequested;

    /// <summary>
    /// Asks the pipe whether the client has closed its end; true only when it has (2026-12-11). The reading of the connection learns it
    /// a moment later, so what depends on the client being there now asks <see cref="HasLeft"/>. A connection made without a pipe, as
    /// in a test, never says.
    /// </summary>
    public Func<bool> ClientClosed { get; init; } = static () => false;

    /// <summary>Whether the client is gone: the connection is closing, or its pipe says the client has closed its end.</summary>
    public bool HasLeft => IsClosing || ClientClosed();

    /// <summary>Serves the client until it disconnects, breaks the protocol, or the Host stops.</summary>
    public async Task RunAsync()
    {
        try
        {
            while (await _channel.ReadAsync(_closing.Token).ConfigureAwait(false) is { } envelope)
            {
                if (_broken)
                {
                    // A request broke the protocol: nothing read after its error was sent is answered (§7.5).
                    return;
                }

                if (envelope.Kind == EnvelopeKind.Cancel)
                {
                    Cancel(envelope.Id);
                }
                else if (envelope.Kind != EnvelopeKind.Request || !Begin(envelope))
                {
                    await TrySendAsync(Error(envelope.Id, ErrorCodes.UnknownKindOrMethod, "Only requests and cancels are accepted, and a request id is used once at a time.")).ConfigureAwait(false);
                    return;
                }
            }
        }
        catch (FrameProtocolException malformed)
        {
            _log.Warn("pipe", $"a client broke the protocol: {malformed.Code.Value}");
            await TrySendAsync(Error(0, malformed.Code, malformed.Message)).ConfigureAwait(false);
        }
        catch (Exception gone) when (gone is IOException or ObjectDisposedException or OperationCanceledException)
        {
            // The client went away, or the Host is stopping.
        }
    }

    /// <summary>Starts the event stream of this connection from <paramref name="next"/>, replacing an earlier one.</summary>
    public async Task SubscribeAsync(ulong requestId, long next)
    {
        Subscription? earlier;
        Subscription current;
        lock (_gate)
        {
            earlier = _subscription;
            _subscription = new Subscription(_reader, _channel, requestId, next);
            current = _subscription;
        }

        if (earlier is not null)
        {
            _hub.Remove(earlier);
            await earlier.DisposeAsync().ConfigureAwait(false);
        }

        _hub.Add(current);
        current.Start();
    }

    /// <summary>Sends an envelope; false when the connection is gone or the envelope cannot be sent whole.</summary>
    public async Task<bool> TrySendAsync(Envelope envelope)
    {
        try
        {
            await _channel.WriteAsync(envelope, _closing.Token).ConfigureAwait(false);
            return true;
        }
        catch (Exception unsent) when (unsent is IOException or ObjectDisposedException or OperationCanceledException or FrameProtocolException)
        {
            return false;
        }
    }

    /// <summary>Cancels what the client was waiting for and closes the channel, whatever a request it answered ended with (audit P6).</summary>
    public async ValueTask DisposeAsync()
    {
        await _closing.CancelAsync().ConfigureAwait(false);
        Subscription? subscription;
        Task[] answering;
        lock (_gate)
        {
            (subscription, _subscription) = (_subscription, null);
            answering = [.. _answering];
        }

        try
        {
            if (subscription is not null)
            {
                _hub.Remove(subscription);
                await subscription.DisposeAsync().ConfigureAwait(false);
            }

            // Every request that was being answered has been cancelled; each ends before the channel is closed under it.
            await Task.WhenAll(answering).ConfigureAwait(false);
        }
        catch (Exception failed) when (failed is not OutOfMemoryException)
        {
            _log.Error("pipe", "a connection's requests ended with a failure as it closed", failed);
        }
        finally
        {
            ImageUpload.Dispose();
            await _channel.DisposeAsync().ConfigureAwait(false);
            _closing.Dispose();
        }
    }

    private static Envelope Error(ulong id, ErrorCode code, string message) =>
        new(EnvelopeKind.Error, id, Body: IpcBody.Encode(new ErrorBody(code.Value, message)));

    private void Cancel(ulong requestId)
    {
        if (_inFlight.TryGetValue(requestId, out CancellationTokenSource? request))
        {
            try
            {
                request.Cancel();
            }
            catch (ObjectDisposedException)
            {
                // The request finished between the look and the cancel.
            }
        }
    }

    /// <summary>Starts answering a request; false when its id is already in use or too many are being answered.</summary>
    private bool Begin(Envelope request)
    {
        if (_inFlight.Count >= MaxRequestsInFlight)
        {
            return false;
        }

        CancellationTokenSource? cancellation = CancellationTokenSource.CreateLinkedTokenSource(_closing.Token);
        try
        {
            if (!_inFlight.TryAdd(request.Id, cancellation))
            {
                return false;
            }

            CancellationTokenSource owned = cancellation;
            cancellation = null;
            Observe(request, 0);
            Task answering = Task.Run(() => AnswerAsync(request, owned));
            lock (_gate)
            {
                _answering.RemoveAll(static task => task.IsCompleted);
                _answering.Add(answering);
            }

            return true;
        }
        finally
        {
            cancellation?.Dispose();
        }
    }

    /// <summary>
    /// Runs <paramref name="action"/> once the response of the request being answered has been written, or now when no request
    /// is (plan revision 130, H9): <c>host.stop</c> and <c>host.uninstall</c> answer before the Host stops, as the installed
    /// client showed they did not (its uninstall saw the connection end before the answer).
    /// </summary>
    public static void AfterResponse(Action action)
    {
        ArgumentNullException.ThrowIfNull(action);
        if (Answering.Value is { } after)
        {
            after.Value = action;
        }
        else
        {
            action();
        }
    }

    private async Task AnswerAsync(Envelope request, CancellationTokenSource cancellation)
    {
        try
        {
            var after = new StrongBox<Action?>();
            Answering.Value = after;
            Observe(request, 1);
            JsonElement body = await _router.DispatchAsync(this, request, cancellation.Token).ConfigureAwait(false);
            Observe(request, 2);
            await TrySendAsync(new Envelope(EnvelopeKind.Response, request.Id, request.Method, body)).ConfigureAwait(false);
            after.Value?.Invoke();
        }
        catch (FrameProtocolException malformed)
        {
            // A body that does not match its schema, or a method that does not exist: the protocol is broken (§7.5).
            // The connection is marked broken before the error is sent, so that a client that answers the error at once
            // has nothing more answered (found by a full parallel run on 2026-11-18).
            _broken = true;
            _log.Warn("pipe", $"request {request.Id} broke the protocol: {malformed.Code.Value}");
            await TrySendAsync(Error(request.Id, malformed.Code, malformed.Message)).ConfigureAwait(false);
            await _closing.CancelAsync().ConfigureAwait(false);
        }
        catch (Ag1Exception failed)
        {
            // The code is the log's; the message is the client's, and may quote what the request carried.
            _log.Info("pipe", $"request {request.Id} {Method(request)} was refused: {failed.Code.Value}");
            await TrySendAsync(Error(request.Id, failed.Code, failed.Message)).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            await TrySendAsync(Error(request.Id, ErrorCodes.ToolCancelled, "The request was cancelled.")).ConfigureAwait(false);
        }
        catch (Exception unexpected) when (unexpected is not OutOfMemoryException)
        {
            // A defect in the Host. The client is told rather than left waiting, and the log keeps the type and the stack (P4).
            _log.Error("pipe", $"request {request.Id} {Method(request)} failed: {ErrorCodes.HostDefect.Value}", unexpected);
            await TrySendAsync(Error(request.Id, ErrorCodes.HostDefect, $"The Host failed while answering ({unexpected.GetType().Name}): {unexpected.Message}")).ConfigureAwait(false);
        }
        finally
        {
            _inFlight.TryRemove(request.Id, out _);
            cancellation.Dispose();
        }
    }

    /// <summary>A request's method as the log names it: a known method's name, else that it was another.</summary>
    private static string Method(Envelope request) => request.Method is { Length: > 0 and <= 64 } method && method.All(static one => char.IsAsciiLetterOrDigit(one) || one is '.' or '_')
        ? method
        : "(another method)";
}
