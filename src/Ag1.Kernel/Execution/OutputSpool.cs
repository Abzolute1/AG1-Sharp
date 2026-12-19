using System.IO.Pipelines;
using System.Security.Cryptography;
using Ag1.Domain.Errors;
using Ag1.Domain.Ports;
using Ag1.Domain.Tools;

namespace Ag1.Kernel.Execution;

/// <summary>
/// Takes a tool's output while it runs and stores each stream as a blob (design spec §7.1 CO-5). At most a
/// megabyte of a stream waits in its pipe. Command output additionally buffers up to 8 MiB for redaction.
/// For other streams, when the blob store is slower than the tool, the write that would go
/// beyond it does not complete, the tool host is not read further, and the tool waits.
/// </summary>
/// <remarks>
/// A stream the blob store refuses (a full disk, 2026-12-11) is read to its end all the same, its bytes counted and hashed, so the
/// tool is not stopped by it and its receipt is still checked against what it sent: the operation settles with its exit code, and
/// the stream is named in <see cref="Lost"/> instead of being stored.
/// </remarks>
internal sealed class OutputSpool : IToolOutputSink, IAsyncDisposable
{
    private const int MaxStreams = 8;
    private const long PauseBytes = 1024 * 1024;

    private readonly IBlobStore _blobs;
    private readonly Dictionary<string, (Pipe Pipe, Task<(BlobReference Reference, bool Stored)> Stored)> _streams = new(StringComparer.Ordinal);
    private readonly Dictionary<string, BlobReference> _lost = new(StringComparer.Ordinal);
    private long _nextSeq;
    private bool _completed;

    public CommandOutput Command { get; } = new();

    public OutputSpool(IBlobStore blobs) => _blobs = blobs;

    /// <inheritdoc />
    public async ValueTask WriteAsync(ToolOutputChunk chunk, CancellationToken cancellationToken)
    {
        if (chunk.Seq != _nextSeq || chunk.Data.Length > ToolOutputChunk.MaxBytes || chunk.Stream.Length is 0 or > 32)
        {
            throw new ToolException(ErrorCodes.ToolReceiptInvalid, "The tool host sent an output chunk out of order or out of bounds.");
        }

        _nextSeq++;
        if (!_streams.TryGetValue(chunk.Stream, out (Pipe Pipe, Task<(BlobReference Reference, bool Stored)> Stored) stream))
        {
            if (_streams.Count == MaxStreams)
            {
                throw new ToolException(ErrorCodes.ToolReceiptInvalid, "The tool host opened more output streams than a call may have.");
            }

            var pipe = new Pipe(new PipeOptions(pauseWriterThreshold: PauseBytes, resumeWriterThreshold: PauseBytes / 2, useSynchronizationContext: false));
            stream = (pipe, StoreAsync(pipe.Reader, string.Equals(chunk.Stream, Contracts.Tools.ToolStreams.Output, StringComparison.Ordinal)));
            _streams[chunk.Stream] = stream;
        }

        await stream.Pipe.Writer.WriteAsync(chunk.Data, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>The streams the blob store refused, after <see cref="CompleteAsync"/>: the size and digest of what arrived of each.</summary>
    public IReadOnlyDictionary<string, BlobReference> Lost => _lost;

    /// <summary>Ends every stream and returns where each was stored; one the store refused is in <see cref="Lost"/> instead.</summary>
    public async Task<IReadOnlyDictionary<string, BlobReference>> CompleteAsync()
    {
        _completed = true;
        var stored = new Dictionary<string, BlobReference>(StringComparer.Ordinal);
        foreach ((string name, (Pipe pipe, Task<(BlobReference Reference, bool Stored)> blob)) in _streams)
        {
            await pipe.Writer.CompleteAsync().ConfigureAwait(false);
            (BlobReference reference, bool kept) = await blob.ConfigureAwait(false);
            (kept ? stored : _lost)[name] = reference;
        }

        return stored;
    }

    /// <summary>Ends every stream that is still open. What arrived is stored all the same: it is evidence of what the tool did.</summary>
    public async ValueTask DisposeAsync()
    {
        if (_completed)
        {
            return;
        }

        try
        {
            await CompleteAsync().ConfigureAwait(false);
        }
        catch (Ag1Exception)
        {
            // The output could not be stored; the operation it belongs to is settled without it.
        }
    }

    private async Task<(BlobReference Reference, bool Stored)> StoreAsync(PipeReader reader, bool command)
    {
        if (command)
        {
            Stream input = reader.AsStream();
            await using (input.ConfigureAwait(false))
            {
                return await Command.StoreAsync(input, _blobs).ConfigureAwait(false);
            }
        }

        var content = new HashingStream(reader.AsStream());
        await using (content.ConfigureAwait(false))
        {
            try
            {
                return (await _blobs.PutAsync(content, CancellationToken.None).ConfigureAwait(false), true);
            }
            catch (Exception refused) when (refused is IOException or UnauthorizedAccessException or Ag1Exception)
            {
                // Read on to the end, so the tool is not stopped and what it sent can still be checked against its receipt.
                await content.CopyToAsync(Stream.Null).ConfigureAwait(false);
                return (content.Reference(), false);
            }
        }
    }

    /// <summary>A stream read once, from the start, that counts and hashes every byte read through it.</summary>
    private sealed class HashingStream(Stream inner) : Stream
    {
        private readonly IncrementalHash _hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        private long _bytes;

        public override bool CanRead => true;

        public override bool CanSeek => false;

        public override bool CanWrite => false;

        public override long Length => throw new NotSupportedException();

        public override long Position { get => _bytes; set => throw new NotSupportedException(); }

        public BlobReference Reference() => new(new Domain.Primitives.Sha256Digest(_hash.GetCurrentHash()), _bytes);

        public override int Read(byte[] buffer, int offset, int count) => Read(buffer.AsSpan(offset, count));

        public override int Read(Span<byte> buffer)
        {
            int read = inner.Read(buffer);
            Count(buffer[..read]);
            return read;
        }

        public override Task<int> ReadAsync(byte[] buffer, int offset, int count, CancellationToken cancellationToken) =>
            ReadAsync(buffer.AsMemory(offset, count), cancellationToken).AsTask();

        public override async ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default)
        {
            int read = await inner.ReadAsync(buffer, cancellationToken).ConfigureAwait(false);
            Count(buffer.Span[..read]);
            return read;
        }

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
                _hash.Dispose();
                inner.Dispose();
            }

            base.Dispose(disposing);
        }

        public override async ValueTask DisposeAsync()
        {
            _hash.Dispose();
            await inner.DisposeAsync().ConfigureAwait(false);
            await base.DisposeAsync().ConfigureAwait(false);
        }

        private void Count(ReadOnlySpan<byte> read)
        {
            _hash.AppendData(read);
            _bytes += read.Length;
        }
    }
}
