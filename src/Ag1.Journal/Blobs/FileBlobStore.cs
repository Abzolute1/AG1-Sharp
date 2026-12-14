using System.Globalization;
using System.Security.Cryptography;
using Ag1.Domain.Errors;
using Ag1.Domain.Ports;
using Ag1.Domain.Primitives;

namespace Ag1.Journal.Blobs;

/// <summary>
/// Content-addressed files beside the journal (design spec P1.4 item 10). A write is staged, flushed to disk,
/// renamed into place without replacing, and only then indexed in the <c>blobs</c> table through the journal
/// task. Writing content that is already stored changes nothing, unless the stored file has the wrong length, which it
/// then replaces (audit J11). A read verifies the digest while streaming; its index lookup is a read of the journal,
/// answered by a faulted writer too (audit J5).
/// </summary>
internal sealed class FileBlobStore : IBlobStore
{
    private const int BufferSize = 81_920;

    private readonly JournalPaths _paths;
    private readonly JournalWriter _writer;
    private readonly IIdSource _ids;

    public FileBlobStore(JournalPaths paths, JournalWriter writer, IIdSource ids)
    {
        _paths = paths;
        _writer = writer;
        _ids = ids;
    }

    /// <inheritdoc />
    public async ValueTask<BlobReference> PutAsync(Stream content, CancellationToken cancellationToken)
    {
        // When the length is known up front an oversized blob is refused before a single byte is staged.
        if (content.CanSeek && content.Length - content.Position > IBlobStore.MaxBlobBytes)
        {
            throw new BlobException(ErrorCodes.BlobTooLarge, "A blob may not exceed 256 MiB.");
        }

        Directory.CreateDirectory(_paths.Staging);
        string staged = Path.Combine(_paths.Staging, _ids.Next().ToString("x32", CultureInfo.InvariantCulture) + ".tmp");
        BlobReference reference;
        try
        {
            reference = await StageAsync(content, staged, cancellationToken).ConfigureAwait(false);
            string target = _paths.BlobFile(reference.Digest);
            var stored = new FileInfo(target);
            if (!stored.Exists)
            {
                Directory.CreateDirectory(Path.GetDirectoryName(target)!);
                MoveWithoutReplacing(staged, target);
            }
            else if (stored.Length != reference.Size)
            {
                // A file of this name that is not this long cannot hold these bytes: a crash or a disk fault cut it (audit J11).
                ReplaceDamaged(staged, target, reference.Digest);
            }
        }
        finally
        {
            File.Delete(staged);
        }

        await _writer.IndexBlobAsync(reference.Digest, reference.Size, cancellationToken).ConfigureAwait(false);
        return reference;
    }

    /// <inheritdoc />
    public async ValueTask<Stream> OpenReadAsync(Sha256Digest digest, CancellationToken cancellationToken)
    {
        long size = await _writer.FindBlobSizeAsync(digest, cancellationToken).ConfigureAwait(false)
            ?? throw new BlobException(ErrorCodes.BlobNotFound, $"Blob {digest} is not stored.");
        string path = _paths.BlobFile(digest);
        try
        {
            var file = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read, BufferSize, FileOptions.Asynchronous | FileOptions.SequentialScan);
            return new VerifyingReadStream(file, digest, size);
        }
        catch (Exception error) when (error is FileNotFoundException or DirectoryNotFoundException)
        {
            throw new BlobException(ErrorCodes.BlobDigestMismatch, $"Blob {digest} is indexed but its file is missing.", error);
        }
    }

    /// <inheritdoc />
    public async ValueTask<bool> ExistsAsync(Sha256Digest digest, CancellationToken cancellationToken) =>
        await _writer.FindBlobSizeAsync(digest, cancellationToken).ConfigureAwait(false) is not null
        && File.Exists(_paths.BlobFile(digest));

    /// <summary>Copies <paramref name="content"/> to the staging file while hashing it, then forces it to disk.</summary>
    private static async ValueTask<BlobReference> StageAsync(Stream content, string staged, CancellationToken cancellationToken)
    {
        using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        byte[] buffer = new byte[BufferSize];
        long size = 0;
        var file = new FileStream(staged, FileMode.CreateNew, FileAccess.Write, FileShare.None, BufferSize, FileOptions.Asynchronous);
        await using (file.ConfigureAwait(false))
        {
            int count;
            while ((count = await content.ReadAsync(buffer, cancellationToken).ConfigureAwait(false)) > 0)
            {
                size += count;
                if (size > IBlobStore.MaxBlobBytes)
                {
                    throw new BlobException(ErrorCodes.BlobTooLarge, "A blob may not exceed 256 MiB.");
                }

                hash.AppendData(buffer, 0, count);
                await file.WriteAsync(buffer.AsMemory(0, count), cancellationToken).ConfigureAwait(false);
            }

            await file.FlushAsync(cancellationToken).ConfigureAwait(false);
            FlushToDisk(file);
        }

        return new BlobReference(new Sha256Digest(hash.GetHashAndReset()), size);
    }

    /// <summary>Forces the staged bytes onto the disk before the rename makes them visible; there is no asynchronous form.</summary>
    private static void FlushToDisk(FileStream file) => file.Flush(flushToDisk: true);

    /// <summary>Renames the staged file over a stored file of the wrong length, in one step.</summary>
    /// <exception cref="BlobException"><see cref="ErrorCodes.BlobDigestMismatch"/>: the damaged file is held open and cannot be replaced now.</exception>
    private static void ReplaceDamaged(string staged, string target, Sha256Digest digest)
    {
        try
        {
            File.Move(staged, target, overwrite: true);
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            throw new BlobException(ErrorCodes.BlobDigestMismatch, $"Blob {digest} is stored damaged and is in use, so it could not be replaced now; put it again later.", error);
        }
    }

    /// <summary>Renames the staged file into place. If the same content arrived first from elsewhere, that copy stays.</summary>
    private static void MoveWithoutReplacing(string staged, string target)
    {
        try
        {
            File.Move(staged, target, overwrite: false);
        }
        catch (IOException) when (File.Exists(target))
        {
            // Content-addressed: an existing file with this name already holds these bytes.
        }
    }
}
