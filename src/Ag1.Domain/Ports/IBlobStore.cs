using Ag1.Domain.Primitives;

namespace Ag1.Domain.Ports;

/// <summary>
/// Content-addressed storage for payloads too large for an event (design spec P1.4 item 10). Writing is atomic
/// and idempotent; reading verifies the digest while streaming.
/// </summary>
public interface IBlobStore
{
    /// <summary>The largest blob accepted, in bytes (256 MiB).</summary>
    const long MaxBlobBytes = 256L * 1024 * 1024;

    /// <summary>Stores <paramref name="content"/> and returns its reference. Storing existing content is a no-op.</summary>
    ValueTask<BlobReference> PutAsync(Stream content, CancellationToken cancellationToken);

    /// <summary>
    /// Opens a blob for reading. The returned stream throws an <see cref="Errors.BlobException"/> of class
    /// <see cref="Errors.ErrorClass.Integrity"/> if the bytes do not hash to <paramref name="digest"/>.
    /// </summary>
    ValueTask<Stream> OpenReadAsync(Sha256Digest digest, CancellationToken cancellationToken);

    /// <summary>Whether a blob with this digest is stored and indexed.</summary>
    ValueTask<bool> ExistsAsync(Sha256Digest digest, CancellationToken cancellationToken);
}
