using System.Security.Cryptography;
using Ag1.Domain.Errors;
using Ag1.Domain.Primitives;

namespace Ag1.Journal.Blobs;

/// <summary>
/// Streams a blob file while hashing it. When the file ends, the bytes read must have the expected length and
/// digest; otherwise the read fails with an integrity error rather than returning altered content as if it were
/// complete (design spec P1.4 item 10).
/// </summary>
internal sealed class VerifyingReadStream : Stream
{
    private readonly Stream _inner;
    private readonly IncrementalHash _hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
    private readonly Sha256Digest _expectedDigest;
    private readonly long _expectedSize;
    private long _read;
    private bool _verified;

    public VerifyingReadStream(Stream inner, Sha256Digest expectedDigest, long expectedSize)
    {
        _inner = inner;
        _expectedDigest = expectedDigest;
        _expectedSize = expectedSize;
    }

    /// <inheritdoc />
    public override bool CanRead => true;

    /// <inheritdoc />
    public override bool CanSeek => false;

    /// <inheritdoc />
    public override bool CanWrite => false;

    /// <inheritdoc />
    public override long Length => _expectedSize;

    /// <inheritdoc />
    public override long Position
    {
        get => _read;
        set => throw new NotSupportedException();
    }

    /// <inheritdoc />
    public override int Read(byte[] buffer, int offset, int count) => Read(buffer.AsSpan(offset, count));

    /// <inheritdoc />
    public override int Read(Span<byte> buffer)
    {
        int count = _inner.Read(buffer);
        Account(buffer[..count]);
        return count;
    }

    /// <inheritdoc />
    public override async ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default)
    {
        int count = await _inner.ReadAsync(buffer, cancellationToken).ConfigureAwait(false);
        Account(buffer.Span[..count]);
        return count;
    }

    /// <inheritdoc />
    public override Task<int> ReadAsync(byte[] buffer, int offset, int count, CancellationToken cancellationToken) =>
        ReadAsync(buffer.AsMemory(offset, count), cancellationToken).AsTask();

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

    /// <inheritdoc />
    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            _inner.Dispose();
            _hash.Dispose();
        }

        base.Dispose(disposing);
    }

    private void Account(ReadOnlySpan<byte> bytes)
    {
        if (bytes.IsEmpty)
        {
            VerifyAtEnd();
            return;
        }

        _hash.AppendData(bytes);
        _read += bytes.Length;
        if (_read > _expectedSize)
        {
            throw Mismatch("it is longer than its index entry says");
        }
    }

    private void VerifyAtEnd()
    {
        if (_verified)
        {
            return;
        }

        _verified = true;
        Span<byte> digest = stackalloc byte[Sha256Digest.ByteLength];
        _hash.GetHashAndReset(digest);
        if (_read != _expectedSize)
        {
            throw Mismatch("it is shorter than its index entry says");
        }

        if (new Sha256Digest(digest) != _expectedDigest)
        {
            throw Mismatch("its content does not hash to its name");
        }
    }

    private BlobException Mismatch(string why) =>
        new(ErrorCodes.BlobDigestMismatch, $"Blob {_expectedDigest} failed verification: {why}.");
}
