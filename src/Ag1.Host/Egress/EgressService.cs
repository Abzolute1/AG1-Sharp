using System.Net;
using System.Text;
using System.Text.Json;
using Ag1.Contracts.Ipc;
using Ag1.Domain.Containment;
using Ag1.Domain.Errors;
using Ag1.Domain.Ids;
using Ag1.Domain.Policy;
using Ag1.Domain.Ports;
using Ag1.Domain.Primitives;
using Ag1.Kernel.Sessions;

namespace Ag1.Host.Egress;

/// <summary>
/// Host-mediated egress (design spec §7.6, "Host-mediated egress"; §7.5): the gate the Kernel opens for an
/// operation, and the answer to every <c>egress.fetch</c> of a tool host in tier T3. Each request is judged in
/// the plan's order, recorded journal-first through the operation's ledger, made through
/// <see cref="PinnedHttpEgress"/> to the address that was checked, and handed back in chunks. Closing a gate
/// stops the operation's requests that are still under way and waits until each is recorded.
/// </summary>
internal sealed class EgressService : IEgressGate, IEgressHandler
{
    private readonly Lock _lock = new();
    private readonly Dictionary<OperationId, Opened> _open = [];
    private readonly Dictionary<(object Connection, ulong Request), CancellationTokenSource> _running = [];
    private readonly Dictionary<SessionId, int> _underWay = [];
    private readonly IEgressResolver _resolver;
    private readonly PinnedHttpEgress _http;
    private readonly IBlobStore _blobs;
    private readonly IJournalReader _reader;

    public EgressService(IEgressResolver resolver, IEgressConnector connector, IBlobStore blobs, IJournalReader reader)
    {
        _resolver = resolver;
        _http = new PinnedHttpEgress(connector);
        _blobs = blobs;
        _reader = reader;
    }

    /// <summary>The vault the user's Brave Search key is read from at the send (<see cref="SearchKeys"/>); none adds no key.</summary>
    public ISecretVault? Vault { get; set; }

    /// <summary>
    /// Told of each site a tool host's request contacts, as it starts and as it ends (2026-12-03, the live site icons): the session,
    /// the operation, the host and how far it is. Never told what was sent or answered.
    /// </summary>
    public Action<WebSiteBody>? OnSite { get; set; }

    /// <inheritdoc />
    public IAsyncDisposable Open(EgressGrant grant, IEgressLedger ledger)
    {
        var opened = new Opened(grant, ledger);
        lock (_lock)
        {
            if (!_open.TryAdd(grant.OperationId, opened))
            {
                throw new InvalidOperationException($"The gate of operation {grant.OperationId} is already open.");
            }
        }

        return new Closing(this, opened);
    }

    /// <inheritdoc />
    public async Task FetchAsync(EgressCaller caller, ulong requestId, JsonElement? body, Func<Envelope, ValueTask> send)
    {
        if (caller.Tier != ContainmentTier.WriteNet)
        {
            await EgressWire.RefuseAsync(send, requestId, ErrorCodes.MethodUnavailable, "Only a tool host in the network tier may ask the Host to make a request.").ConfigureAwait(false);
            return;
        }

        if (EgressWire.Shape(body) is not { } request)
        {
            await EgressWire.RefuseAsync(send, requestId, ErrorCodes.EgressRequestInvalid, "The egress request is malformed.").ConfigureAwait(false);
            return;
        }

        if (request.Failure is { } malformed)
        {
            await EgressWire.RefuseAsync(send, requestId, malformed.Code, malformed.Message).ConfigureAwait(false);
            return;
        }

        (Running? running, ErrorCode? refusal) = Register(caller, requestId, request.Fetch.OperationId);
        if (running is null)
        {
            await EgressWire.RefuseAsync(send, requestId, refusal!.Value, refusal == ErrorCodes.EgressRequestInvalid ? "The request id is already in use." : "No operation of this session that may reach the network is running.").ConfigureAwait(false);
            return;
        }

        try
        {
            await RunAsync(running, request, requestId, send).ConfigureAwait(false);
        }
        catch (Ag1Exception unrecorded)
        {
            // The journal refused to record how the request ended. Like a crash, that leaves it open: nothing is known.
            await EgressWire.RefuseAsync(send, requestId, unrecorded.Code, "How the request ended could not be recorded.").ConfigureAwait(false);
        }
        finally
        {
            Unregister(caller, requestId, running);
        }
    }

    /// <inheritdoc />
    public void Cancel(EgressCaller caller, JsonElement? body)
    {
        ulong requestId;
        try
        {
            requestId = IpcBody.Decode<EgressCancelBody>(body).RequestId;
        }
        catch (FrameProtocolException)
        {
            // A cancel that names nothing stops nothing.
            return;
        }

        lock (_lock)
        {
            if (_running.TryGetValue((caller.Connection, requestId), out CancellationTokenSource? stop))
            {
                stop.Cancel();
            }
        }
    }

    private (Running? Running, ErrorCode? Refusal) Register(EgressCaller caller, ulong requestId, OperationId operation)
    {
        lock (_lock)
        {
            if (_running.ContainsKey((caller.Connection, requestId)))
            {
                return (null, ErrorCodes.EgressRequestInvalid);
            }

            if (!_open.TryGetValue(operation, out Opened? opened) || opened.Grant.SessionId != caller.Session || opened.Closed)
            {
                return (null, ErrorCodes.EgressNotInOperation);
            }

            var stop = CancellationTokenSource.CreateLinkedTokenSource(opened.Closing.Token);
            var done = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            int position = _underWay.GetValueOrDefault(caller.Session) + 1;
            _underWay[caller.Session] = position;
            _running[(caller.Connection, requestId)] = stop;
            opened.Requests.Add(done.Task);
            return (new Running(opened, stop, done, position), null);
        }
    }

    private void Unregister(EgressCaller caller, ulong requestId, Running running)
    {
        lock (_lock)
        {
            _running.Remove((caller.Connection, requestId));
            running.Opened.Requests.Remove(running.Done.Task);
            int left = _underWay[caller.Session] - 1;
            if (left == 0)
            {
                _underWay.Remove(caller.Session);
            }
            else
            {
                _underWay[caller.Session] = left;
            }
        }

        running.Stop.Dispose();
        running.Done.TrySetResult();
    }

    /// <summary>
    /// Records the request, judges it, makes it, records how it ended, and answers. From the moment it is
    /// recorded, every way out records exactly one end.
    /// </summary>
    private async Task RunAsync(Running running, EgressShaped request, ulong requestId, Func<Envelope, ValueTask> send)
    {
        IEgressLedger ledger = running.Opened.Ledger;
        CancellationToken stop = running.Stop.Token;
        int seq;
        try
        {
            BlobReference url = await PutAsync(Encoding.UTF8.GetBytes(request.Fetch.Target)).ConfigureAwait(false);
            Sha256Digest? body = request.Body.Length > 0 ? (await PutAsync(request.Body).ConfigureAwait(false)).Digest : null;
            seq = await ledger.RequestedAsync(request.Fetch.Method, request.Destination.Origin, url.Digest, request.Body.Length, body).ConfigureAwait(false);
        }
        catch (Ag1Exception unrecorded)
        {
            await EgressWire.RefuseAsync(send, requestId, unrecorded.Code, "The request could not be recorded, so it was not made.").ConfigureAwait(false);
            return;
        }

        try
        {
            (ErrorCode? denial, IPAddress? address) = await JudgeAsync(running, request, stop).ConfigureAwait(false);
            if (denial is { } refused)
            {
                await ledger.DeniedAsync(seq, EgressWire.Name(refused), address is not null && refused == ErrorCodes.EgressPrivateAddress ? address.ToString() : null).ConfigureAwait(false);
                await EgressWire.RefuseAsync(send, requestId, refused, $"The request was refused: {EgressWire.Name(refused)}.").ConfigureAwait(false);
                Site(running, request, WebSiteStates.Failed);
                return;
            }

            Site(running, request, Tools.Arguments.WebSearchProviders.Origins.Contains(request.Destination.Origin, StringComparer.Ordinal) ? WebSiteStates.Searching : WebSiteStates.Reading);
            KeyValuePair<string, string>[] headers = await SearchKeys.WithKeyAsync(Vault, request.Destination.Origin, request.Headers, stop).ConfigureAwait(false);
            EgressExchange exchange = await _http.SendAsync(request.Destination, address!, request.Fetch.Method, headers, request.Fetch.Body is null ? null : request.Body, request.Fetch.MaxResponseBytes, stop).ConfigureAwait(false);
            BlobReference stored = await PutAsync(exchange.Body).ConfigureAwait(false);
            await ledger.CompletedAsync(seq, request.Destination.Origin, exchange.Status, address!.ToString(), stored.Digest, exchange.Body.Length, exchange.Truncated).ConfigureAwait(false);
            Site(running, request, exchange.Status is >= 200 and < 400 ? WebSiteStates.Read : WebSiteStates.Failed);
            await EgressWire.AnswerAsync(send, requestId, exchange, stored.Digest).ConfigureAwait(false);
        }
        catch (Ag1Exception failed) when (failed.Code == ErrorCodes.EgressConnectFailed || failed.Code == ErrorCodes.EgressTransferFailed)
        {
            Site(running, request, WebSiteStates.Failed);
            await EgressWire.FailAsync(ledger, seq, failed.Code, send, requestId).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (stop.IsCancellationRequested)
        {
            Site(running, request, WebSiteStates.Failed);
            await EgressWire.FailAsync(ledger, seq, ErrorCodes.EgressTransferFailed, send, requestId).ConfigureAwait(false);
        }
    }

    /// <summary>Tells <see cref="OnSite"/> how far a request's site is; a listener that fails changes nothing of the request.</summary>
    private void Site(Running running, EgressShaped request, string state)
    {
        try
        {
            OnSite?.Invoke(new WebSiteBody(running.Opened.Grant.SessionId, running.Opened.Grant.OperationId, request.Destination.Host, state));
        }
        catch (Exception ignored) when (ignored is InvalidOperationException or ObjectDisposedException)
        {
            // Nobody can be told; the request is recorded either way.
        }
    }

    /// <summary>
    /// The checks that follow the recording, in the plan's order: the limits, the origin against the operation,
    /// scheme and port, the host's form, resolution, the addresses, the allow-list. Returns the refusal, or none
    /// and the address to connect to.
    /// </summary>
    private async Task<(ErrorCode? Denial, IPAddress? Address)> JudgeAsync(Running running, EgressShaped request, CancellationToken stop)
    {
        if (running.Position > EgressRequestRules.MaxConcurrentPerSession || request.Body.Length > EgressRequestRules.MaxBodyBytes)
        {
            return (ErrorCodes.EgressLimitExceeded, null);
        }

        if (!running.Opened.Grant.Origins.Contains(request.Destination.Origin, StringComparer.Ordinal))
        {
            return (ErrorCodes.EgressOutsideOperation, null);
        }

        if (request.Destination.Refusal() is { } fixedRule)
        {
            return (fixedRule, null);
        }

        IReadOnlyList<IPAddress> addresses;
        try
        {
            addresses = await _resolver.ResolveAsync(request.Destination.Host, stop).ConfigureAwait(false);
        }
        catch (Exception unresolved) when (unresolved is System.Net.Sockets.SocketException or IOException or ArgumentException)
        {
            addresses = [];
        }

        if (addresses.Count == 0)
        {
            return (ErrorCodes.EgressNameNotResolved, null);
        }

        // Every address of the answer must be public; the first that is not is the reason.
        if (addresses.FirstOrDefault(static address => !EgressAddressRules.IsPublic(address.GetAddressBytes())) is { } refused)
        {
            return (ErrorCodes.EgressPrivateAddress, refused);
        }

        // Without an approval the origin must be on the list of the turn's policy and on the list as it is now:
        // a removal counts at once, an addition from the next turn (plan revision 10).
        EgressGrant grant = running.Opened.Grant;
        if (!grant.Authorized && !(grant.Lists(request.Destination.Host) && (await PolicyStore.ReadAsync(_reader, stop).ConfigureAwait(false)).AllowsEgressTo(request.Destination.Host)))
        {
            return (ErrorCodes.EgressNotAllowed, null);
        }

        return (null, addresses[0]);
    }

    private async Task<BlobReference> PutAsync(byte[] content)
    {
        using var stream = new MemoryStream(content, writable: false);
        return await _blobs.PutAsync(stream, CancellationToken.None).ConfigureAwait(false);
    }

    private async ValueTask CloseAsync(Opened opened)
    {
        Task[] requests;
        lock (_lock)
        {
            opened.Closed = true;
            _open.Remove(opened.Grant.OperationId);
            requests = [.. opened.Requests];
        }

        await opened.Closing.CancelAsync().ConfigureAwait(false);
        await Task.WhenAll(requests).ConfigureAwait(false);
        opened.Closing.Dispose();
    }

    /// <summary>One open gate: its grant, its ledger, and the requests under way.</summary>
    private sealed class Opened(EgressGrant grant, IEgressLedger ledger)
    {
        public EgressGrant Grant { get; } = grant;

        public IEgressLedger Ledger { get; } = ledger;

        public CancellationTokenSource Closing { get; } = new();

        public HashSet<Task> Requests { get; } = [];

        public bool Closed { get; set; }
    }

    /// <summary>One request under way: its gate, what stops it, what says it has ended, and how many of its session were under way with it.</summary>
    private sealed record Running(Opened Opened, CancellationTokenSource Stop, TaskCompletionSource Done, int Position);

    private sealed class Closing(EgressService owner, Opened opened) : IAsyncDisposable
    {
        private int _closed;

        public ValueTask DisposeAsync() => Interlocked.Exchange(ref _closed, 1) == 0 ? owner.CloseAsync(opened) : ValueTask.CompletedTask;
    }
}
