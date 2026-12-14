namespace Ag1.Testing;

/// <summary>A read-only stream of zero bytes of a chosen length that holds no memory, for size-limit tests.</summary>
public sealed class ZeroStream : Stream
{
    private readonly long _length;
    private readonly bool _seekable;
    private long _position;

    /// <summary>Creates a stream of <paramref name="length"/> zero bytes.</summary>
    /// <param name="length">How many bytes the stream yields.</param>
    /// <param name="seekable">Whether the stream admits to knowing its length.</param>
    public ZeroStream(long length, bool seekable)
    {
        _length = length;
        _seekable = seekable;
    }

    /// <inheritdoc />
    public override bool CanRead => true;

    /// <inheritdoc />
    public override bool CanSeek => _seekable;

    /// <inheritdoc />
    public override bool CanWrite => false;

    /// <inheritdoc />
    public override long Length => _seekable ? _length : throw new NotSupportedException();

    /// <inheritdoc />
    public override long Position
    {
        get => _position;
        set => throw new NotSupportedException();
    }

    /// <inheritdoc />
    public override int Read(byte[] buffer, int offset, int count) => Read(buffer.AsSpan(offset, count));

    /// <inheritdoc />
    public override int Read(Span<byte> buffer)
    {
        int count = (int)Math.Min(buffer.Length, _length - _position);
        buffer[..count].Clear();
        _position += count;
        return count;
    }

    /// <inheritdoc />
    public override ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default) =>
        ValueTask.FromResult(Read(buffer.Span));

    /// <inheritdoc />
    public override void Flush()
    {
    }

    /// <inheritdoc />
    public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();

    /// <inheritdoc />
    public override void SetLength(long value) => throw new NotSupportedException();

    /// <inheritdoc />
    public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
}
