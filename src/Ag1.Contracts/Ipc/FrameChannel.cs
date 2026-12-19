using System.Threading.Channels;

namespace Ag1.Contracts.Ipc;

/// <summary>
/// One end of a framed channel (design spec §7.5): envelopes are read by one reader, and written by any
/// number of tasks, each frame whole and in turn.
/// </summary>
public sealed class FrameChannel : IAsyncDisposable
{
    private readonly Stream _input;
    private readonly Stream _output;
    // Holding the single slot owns the write. Completing the channel releases every queued
    // writer, even when the in-flight write has not yet observed that its stream closed.
    private readonly Channel<bool> _gate = Channel.CreateBounded<bool>(1);

    /// <summary>Creates a channel that reads from <paramref name="input"/> and writes to <paramref name="output"/>; they may be one stream.</summary>
    public FrameChannel(Stream input, Stream output)
    {
        _input = input;
        _output = output;
    }

    /// <summary>Writes one envelope. Cancelling gives up only the wait for a turn: a frame that was begun is finished.</summary>
    public async ValueTask WriteAsync(Envelope envelope, CancellationToken cancellationToken)
    {
        byte[] payload = EnvelopeCodec.Encode(envelope);
        try
        {
            await _gate.Writer.WriteAsync(true, cancellationToken).ConfigureAwait(false);
        }
        catch (ChannelClosedException closed)
        {
            throw new ObjectDisposedException("The frame channel has closed.", closed);
        }

        try
        {
            await FrameCodec.WriteFrameAsync(_output, payload, CancellationToken.None).ConfigureAwait(false);
        }
        finally
        {
            _gate.Reader.TryRead(out _);
        }
    }

    /// <summary>The next envelope; null when the other end has closed the channel.</summary>
    /// <exception cref="FrameProtocolException">What arrived is not a frame or not an envelope.</exception>
    public ValueTask<Envelope?> ReadAsync(CancellationToken cancellationToken) => ReadAsync(FrameCodec.MaxPayloadLength, cancellationToken);

    /// <summary>The next envelope, of at most <paramref name="maxPayload"/> bytes (audit 2026-12-02, P14); null when the other end has closed the channel.</summary>
    /// <exception cref="FrameProtocolException">What arrived is not a frame, is over the limit, or is not an envelope.</exception>
    public async ValueTask<Envelope?> ReadAsync(int maxPayload, CancellationToken cancellationToken) =>
        await FrameCodec.ReadFrameAsync(_input, maxPayload, cancellationToken).ConfigureAwait(false) is { } payload ? EnvelopeCodec.Decode(payload) : null;

    /// <summary>Closes both directions. A read or write that is waiting ends with an error.</summary>
    public async ValueTask DisposeAsync()
    {
        if (!_gate.Writer.TryComplete())
        {
            return;
        }

        try
        {
            await _input.DisposeAsync().ConfigureAwait(false);
        }
        finally
        {
            if (!ReferenceEquals(_input, _output))
            {
                await _output.DisposeAsync().ConfigureAwait(false);
            }
        }
    }
}
