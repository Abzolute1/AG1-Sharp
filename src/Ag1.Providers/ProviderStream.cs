using System.IO.Pipelines;
using Ag1.Contracts.Model;
using Ag1.Domain.Errors;
using Ag1.Domain.Ports;
using Ag1.Domain.Providers;
using Ag1.Providers.Sse;

namespace Ag1.Providers;

/// <summary>
/// One exchange with a provider, read event by event (plan revision 62, design notes C4 to
/// C6; plan revision 63, design notes C1). Every failure of the exchange becomes the
/// response's one <see cref="Error"/>: what the egress refused, the status and <c>error.type</c> of a failed response,
/// a broken or truncated stream, a wait that ran out. Only the caller's own cancellation propagates. What the events
/// mean is the protocol's <see cref="IEventMapper"/>.
/// </summary>
internal sealed class ProviderStream : IAsyncDisposable
{
    private readonly IEgressClient _egress;
    private readonly EgressRequest _request;
    private readonly IEventMapper _events;
    private readonly StreamWatch _watch;
    private readonly bool _images;
    private readonly CancellationToken _caller;
    private readonly TimeProvider _time;
    private readonly Queue<ModelEvent> _pending = new();
    private readonly List<ModelEvent> _batch = [];
    private EgressResponse? _response;
    private PipeReader? _reader;
    private IAsyncEnumerator<SseEvent>? _sse;
    private bool _began;
    private bool _done;

    public ProviderStream(IEgressClient egress, EgressRequest request, IEventMapper events, ProviderProfile profile, TimeProvider time, CancellationToken caller, bool images = false)
    {
        _egress = egress;
        _request = request;
        _events = events;
        _caller = caller;
        _time = time;
        _images = images;
        int idle = images ? Math.Max(300_000, profile.EffectiveIdleTimeoutMs) : profile.EffectiveIdleTimeoutMs;
        _watch = new StreamWatch(time, profile.EffectivePrefillTimeoutMs, idle, caller);
    }

    /// <summary>The events of kinds the adapter does not know, ignored so far.</summary>
    public int Ignored => _events.Ignored;

    /// <summary>The next event, or null when the response is over.</summary>
    public async ValueTask<ModelEvent?> NextAsync()
    {
        while (_pending.Count == 0 && !_done)
        {
            _batch.Clear();
            try
            {
                await AdvanceAsync().ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (_watch.TimedOut)
            {
                _events.Fail(_batch, ErrorCodes.ProviderTimedOut);
            }
            catch (SseProtocolException)
            {
                _events.Fail(_batch, ErrorCodes.SseProtocol);
            }
            catch (Ag1Exception refused) when (!_caller.IsCancellationRequested)
            {
                // The egress's own words, which name what was refused or not reached, already redacted (P3).
                _events.Fail(_batch, refused.Code, words: ProviderFailure.Clean(refused.Message));
            }
            catch (IOException) when (!_caller.IsCancellationRequested)
            {
                _events.Fail(_batch, ErrorCodes.ProviderTransferFailed);
            }

            foreach (ModelEvent one in _batch)
            {
                // A failure after the response began carries the id the response's headers gave the request (P3).
                _pending.Enqueue(one is Error { RequestId: null } failed && _response is not null && ProviderFailure.RequestIdOf(_response) is { } id ? failed with { RequestId = id } : one);
            }

            _done |= _events.Ended;
        }

        return _pending.TryDequeue(out ModelEvent? next) ? next : null;
    }

    public async ValueTask DisposeAsync()
    {
        if (_sse is not null)
        {
            await _sse.DisposeAsync().ConfigureAwait(false);
        }

        if (_reader is not null)
        {
            await _reader.CompleteAsync().ConfigureAwait(false);
        }

        if (_response is not null)
        {
            await _response.DisposeAsync().ConfigureAwait(false);
        }

        _watch.Dispose();
    }

    private async Task AdvanceAsync()
    {
        if (_sse is null)
        {
            await OpenAsync().ConfigureAwait(false);
            return;
        }

        if (!await _sse.MoveNextAsync().ConfigureAwait(false))
        {
            // The stream is over whatever it held: nothing is read again.
            _events.End(_batch);
            _done = true;
            return;
        }

        _events.Map(_sse.Current, _batch);
        if (_batch.Exists(static one => one is PromptProgress))
        {
            _watch.Progressed();
        }

        if (!_began && _events.Began)
        {
            _began = true;
            _watch.ContentBegan();
        }
    }

    private async Task OpenAsync()
    {
        _response = await _egress.SendAsync(_request, _watch.Token).ConfigureAwait(false);
        if (_response.Status != 200)
        {
            // The wait the provider asks for is read before the body, against the clock of the moment it answered (plan
            // revision 64, C2); the policy decides whether it is honoured.
            int? retryAfter = RetryPolicy.ParseRetryAfterMs(_response.Header("retry-after"), _time.GetUtcNow());

            // The class is the status's and the type's alone; the words and the request id are kept to be shown (P3).
            (string? type, string? words, string? requestId) = await ProviderFailure.ReadAsync(_response.Body, _watch.Token).ConfigureAwait(false);
            _events.Fail(_batch, ProviderErrors.Classify(_response.Status, type), retryAfter, words, ProviderFailure.RequestIdOf(_response) ?? requestId);
            return;
        }

        if (_response.Header("content-type") is not { } media || !media.StartsWith("text/event-stream", StringComparison.OrdinalIgnoreCase))
        {
            _events.Fail(_batch, ErrorCodes.ProviderResponseMalformed);
            return;
        }

        _reader = PipeReader.Create(new WatchedStream(_response.Body, _watch), new StreamPipeReaderOptions(leaveOpen: true));
        _sse = new SseDecoder(_images).ReadAsync(_reader, _watch.Token).GetAsyncEnumerator(_watch.Token);

        // The response's first event names the body that left, by digest (audit 2026-12-02, V15): the journal records it with the answer.
        ReadOnlySpan<byte> body = _request.Body is { } sent ? sent.Span : [];
        _batch.Add(new RequestSent(Domain.Primitives.Sha256Digest.Compute(body).ToString(), body.Length));
    }
}
