using Ag1.Domain.Providers;

namespace Ag1.LiveSmoke;

/// <summary>
/// A response body read through to the Host as it arrives, every byte also given to a <see cref="SseMetaReader"/>. Disposing it
/// disposes the provider's response, which closes the HTTP stream, and then reports the exchange closed, once: whether the stream
/// was read to its end or closed early, as a cancelled turn closes it.
/// </summary>
internal sealed class TappedBody : Stream
{
    private readonly EgressResponse _response;
    private readonly SseMetaReader _reader;
    private readonly Action<bool> _closed;
    private bool _ended;
    private int _disposed;

    /// <summary>The body of <paramref name="response"/>, read into <paramref name="reader"/>.</summary>
    /// <param name="response">The provider's response, which this body owns.</param>
    /// <param name="reader">Where every byte also goes.</param>
    /// <param name="closed">Called once when the body is disposed, with whether it was read to its end.</param>
    public TappedBody(EgressResponse response, SseMetaReader reader, Action<bool> closed)
    {
        _response = response;
        _reader = reader;
        _closed = closed;
    }

    public override bool CanRead => true;

    public override bool CanSeek => false;

    public override bool CanWrite => false;

    public override long Length => throw new NotSupportedException();

    public override long Position { get => throw new NotSupportedException(); set => throw new NotSupportedException(); }

    public override async ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default)
    {
        int read = await _response.Body.ReadAsync(buffer, cancellationToken).ConfigureAwait(false);
        Take(buffer.Span[..read]);
        return read;
    }

    public override Task<int> ReadAsync(byte[] buffer, int offset, int count, CancellationToken cancellationToken) =>
        ReadAsync(buffer.AsMemory(offset, count), cancellationToken).AsTask();

    public override int Read(byte[] buffer, int offset, int count)
    {
        int read = _response.Body.Read(buffer, offset, count);
        Take(buffer.AsSpan(offset, read));
        return read;
    }

    public override void Flush()
    {
    }

    public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();

    public override void SetLength(long value) => throw new NotSupportedException();

    public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();

    public override async ValueTask DisposeAsync()
    {
        if (Interlocked.Exchange(ref _disposed, 1) == 0)
        {
            try
            {
                await _response.DisposeAsync().ConfigureAwait(false);
            }
            finally
            {
                _reader.Finish();
                _closed(_ended);
            }
        }

        await base.DisposeAsync().ConfigureAwait(false);
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing && Interlocked.Exchange(ref _disposed, 1) == 0)
        {
            try
            {
                _response.Body.Dispose();
            }
            finally
            {
                _reader.Finish();
                _closed(_ended);
            }
        }

        base.Dispose(disposing);
    }

    private void Take(ReadOnlySpan<byte> bytes)
    {
        if (bytes.IsEmpty)
        {
            _ended = true;
            return;
        }

        _reader.Feed(bytes);
    }
}
