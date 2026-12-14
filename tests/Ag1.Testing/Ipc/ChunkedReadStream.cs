namespace Ag1.Testing.Ipc;

/// <summary>
/// A read-only stream that hands out its content in caller-chosen pieces, to prove that a reader copes with any
/// split of the bytes across reads. After the listed pieces it returns the rest in one read, then end-of-stream.
/// </summary>
public sealed class ChunkedReadStream : Stream
{
    private readonly ReadOnlyMemory<byte> _content;
    private readonly Queue<int> _chunkSizes;
    private int _position;

    /// <summary>Creates a stream over <paramref name="content"/> whose first reads return <paramref name="chunkSizes"/> bytes each.</summary>
    public ChunkedReadStream(ReadOnlyMemory<byte> content, params int[] chunkSizes)
    {
        _content = content;
        _chunkSizes = new Queue<int>(chunkSizes);
    }

    /// <inheritdoc />
    public override bool CanRead => true;

    /// <inheritdoc />
    public override bool CanSeek => false;

    /// <inheritdoc />
    public override bool CanWrite => false;

    /// <inheritdoc />
    public override long Length => _content.Length;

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
        int remaining = _content.Length - _position;
        int chunk = _chunkSizes.Count > 0 ? _chunkSizes.Dequeue() : remaining;
        int count = Math.Min(Math.Min(chunk, remaining), buffer.Length);
        _content.Span.Slice(_position, count).CopyTo(buffer);
        _position += count;
        return count;
    }

    /// <inheritdoc />
    public override ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default) =>
        ValueTask.FromResult(Read(buffer.Span));

    /// <inheritdoc />
    public override Task<int> ReadAsync(byte[] buffer, int offset, int count, CancellationToken cancellationToken) =>
        Task.FromResult(Read(buffer.AsSpan(offset, count)));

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
