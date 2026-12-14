using System.Collections.Concurrent;
using Ag1.Contracts.Ipc;
using Ag1.Domain.Errors;
using Ag1.Domain.Policy;
using Ag1.Domain.Primitives;
using Ag1.ToolHost.Execution;

namespace Ag1.ToolHost.Server;

/// <summary>
/// The tool host's side of Host-mediated egress (design spec §7.5, revisions 7 and 8). Requests carry ids of
/// the tool host's own, a space apart from the Host's: a <c>response</c> or an <c>error</c> with such an id, and
/// an <c>egress.chunk</c> naming it, belong to a request made here. The server hands each to
/// <see cref="Accept"/> before it reads the next frame, so a chunk is taken before another is read.
/// </summary>
internal sealed class EgressClient : IEgressChannel
{
    private readonly FrameWriter _writer;
    private readonly ConcurrentDictionary<ulong, Pending> _pending = new();
    private long _lastId;

    public EgressClient(FrameWriter writer) => _writer = writer;

    /// <inheritdoc />
    public async Task<EgressOutcome> FetchAsync(EgressFetchBody fetch, CancellationToken cancellationToken)
    {
        ulong id = (ulong)Interlocked.Increment(ref _lastId);
        var pending = new Pending();
        _pending[id] = pending;
        try
        {
            await _writer.WriteAsync(new Envelope(EnvelopeKind.Request, id, EgressMethods.Fetch, IpcBody.Encode(fetch)), CancellationToken.None).ConfigureAwait(false);
            return await pending.Outcome.Task.WaitAsync(cancellationToken).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            // Sent before the tool ends, so the Host hears of it before the call's result.
            await CancelAsync(id).ConfigureAwait(false);
            throw;
        }
        finally
        {
            _pending.TryRemove(id, out _);
        }
    }

    /// <summary>
    /// Takes one frame of the Host's that is not a request: the answer to a request made here, or a piece of its
    /// body. Returns false when the frame belongs to no request this client is waiting for; such a frame is a late
    /// answer to a request that was given up, and is dropped.
    /// </summary>
    /// <exception cref="FrameProtocolException">The frame is malformed, or a chunk does not fit the response it belongs to.</exception>
    public bool Accept(Envelope envelope)
    {
        switch (envelope)
        {
            case { Kind: EnvelopeKind.Response, Method: EgressMethods.Fetch }:
                return _pending.TryGetValue(envelope.Id, out Pending? answered) && answered.Respond(IpcBody.Decode<EgressFetchResultBody>(envelope.Body));
            case { Kind: EnvelopeKind.Error }:
                return _pending.TryGetValue(envelope.Id, out Pending? refused) && refused.Refuse(IpcBody.Decode<ErrorBody>(envelope.Body));
            case { Kind: EnvelopeKind.Event, Method: EgressMethods.Chunk }:
                EgressChunkBody chunk = IpcBody.Decode<EgressChunkBody>(envelope.Body);
                return _pending.TryGetValue(chunk.RequestId, out Pending? receiving) && receiving.Take(chunk);
            default:
                throw new FrameProtocolException(ErrorCodes.UnknownKindOrMethod, "The frame is not one a tool host takes.");
        }
    }

    private async Task CancelAsync(ulong id)
    {
        try
        {
            await _writer.WriteAsync(new Envelope(EnvelopeKind.Event, id, EgressMethods.Cancel, IpcBody.Encode(new EgressCancelBody(id))), CancellationToken.None).ConfigureAwait(false);
        }
        catch (Exception gone) when (gone is IOException or ObjectDisposedException)
        {
            // The Host is gone; there is nothing left to stop.
        }
    }

    /// <summary>One request waiting for its answer, and the body as its chunks arrive in order.</summary>
    private sealed class Pending
    {
        private readonly Lock _gate = new();
        private EgressFetchResultBody? _result;
        private byte[] _body = [];
        private int _filled;
        private long _nextSeq;

        public TaskCompletionSource<EgressOutcome> Outcome { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public bool Respond(EgressFetchResultBody result)
        {
            lock (_gate)
            {
                if (_result is not null || result.Bytes is < 0 or > EgressRequestRules.MaxResponseBytes)
                {
                    throw new FrameProtocolException(ErrorCodes.EnvelopeInvalid, "A request was answered twice, or with a length no response may have.");
                }

                _result = result;
                _body = new byte[result.Bytes];
                return Finish();
            }
        }

        public bool Refuse(ErrorBody refusal)
        {
            Outcome.TrySetResult(new EgressOutcome(null, [], refusal));
            return true;
        }

        public bool Take(EgressChunkBody chunk)
        {
            lock (_gate)
            {
                byte[]? data = EgressMessages.Decode(chunk.Data);
                if (_result is null || data is null || data.Length is 0 or > EgressMessages.MaxChunkBytes || chunk.Seq != _nextSeq || _filled + data.Length > _body.Length)
                {
                    throw new FrameProtocolException(ErrorCodes.EnvelopeInvalid, "A chunk of a response is out of order, too large or not base64.");
                }

                data.CopyTo(_body, _filled);
                _filled += data.Length;
                _nextSeq++;
                return Finish();
            }
        }

        /// <summary>Completes once the body has the length the response named; its digest must be the one named too.</summary>
        private bool Finish()
        {
            if (_filled < _body.Length)
            {
                return true;
            }

            if (Sha256Digest.Compute(_body) != _result!.Sha256)
            {
                throw new FrameProtocolException(ErrorCodes.EnvelopeInvalid, "The body of a response does not hash to the digest it named.");
            }

            Outcome.TrySetResult(new EgressOutcome(_result, _body, null));
            return true;
        }
    }
}
