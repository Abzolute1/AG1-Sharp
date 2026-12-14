using Ag1.Contracts.Ipc;

namespace Ag1.ToolHost.Server;

/// <summary>
/// The one writer of the channel to the Host, which it owns. Output events of a running tool and responses are
/// written by different tasks; each frame goes out whole and in turn.
/// </summary>
internal sealed class FrameWriter : IDisposable
{
    private readonly Stream _output;
    private readonly SemaphoreSlim _gate = new(1, 1);

    public FrameWriter(Stream output) => _output = output;

    /// <summary>Writes one envelope. Cancelling only gives up the wait for a turn: a frame that was begun is finished.</summary>
    public async ValueTask WriteAsync(Envelope envelope, CancellationToken cancellationToken)
    {
        byte[] payload = EnvelopeCodec.Encode(envelope);
        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            await FrameCodec.WriteFrameAsync(_output, payload, CancellationToken.None).ConfigureAwait(false);
            await _output.FlushAsync(CancellationToken.None).ConfigureAwait(false);
        }
        finally
        {
            _gate.Release();
        }
    }

    /// <summary>Closes the channel.</summary>
    public void Dispose()
    {
        _output.Dispose();
        _gate.Dispose();
    }
}
