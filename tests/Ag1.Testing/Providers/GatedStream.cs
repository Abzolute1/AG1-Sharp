namespace Ag1.Testing.Providers;

/// <summary>A body that hands out what it is fed, then waits, observing cancellation, for more.</summary>
public sealed class GatedStream : Stream
{
    private readonly Queue<byte[]> _chunks = new();
    private readonly SemaphoreSlim _ready = new(0);
    private readonly Lock _gate = new();
    private TaskCompletionSource _waiting = new(TaskCreationOptions.RunContinuationsAsynchronously);

    public GatedStream(byte[] first)
    {
        _chunks.Enqueue(first);
        _ready.Release();
    }

    /// <summary>Completed when the reader has taken everything fed so far and waits for more.</summary>
    public Task Waiting
    {
        get
        {
            lock (_gate)
            {
                return _waiting.Task;
            }
        }
    }

    public override bool CanRead => true;

    public override bool CanSeek => false;

    public override bool CanWrite => false;

    public override long Length => throw new NotSupportedException();

    public override long Position { get => throw new NotSupportedException(); set => throw new NotSupportedException(); }

    /// <summary>Feeds <paramref name="bytes"/>; <see cref="Waiting"/> then completes only once the reader is waiting again.</summary>
    public Task FeedAsync(byte[] bytes)
    {
        lock (_gate)
        {
            _chunks.Enqueue(bytes);
            _waiting = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        }

        _ready.Release();
        return Task.CompletedTask;
    }

    public override async ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default)
    {
        lock (_gate)
        {
            if (_chunks.Count == 0)
            {
                _waiting.TrySetResult();
            }
        }

        await _ready.WaitAsync(cancellationToken);
        byte[] chunk;
        lock (_gate)
        {
            chunk = _chunks.Dequeue();
        }

        chunk.CopyTo(buffer);
        return chunk.Length;
    }

    public override int Read(byte[] buffer, int offset, int count) => throw new NotSupportedException();

    public override void Flush()
    {
    }

    public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();

    public override void SetLength(long value) => throw new NotSupportedException();

    public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            _ready.Dispose();
        }

        base.Dispose(disposing);
    }
}
