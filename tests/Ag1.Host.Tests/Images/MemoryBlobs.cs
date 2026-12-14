using System.Collections.Concurrent;
using Ag1.Domain.Ports;
using Ag1.Domain.Primitives;

namespace Ag1.Host.Tests.Images;

/// <summary>A blob store in memory: what was put is read back byte for byte.</summary>
internal sealed class MemoryBlobs : IBlobStore
{
    private readonly ConcurrentDictionary<Sha256Digest, byte[]> _blobs = new();

    public int Count => _blobs.Count;

    public byte[] Read(Sha256Digest digest) => _blobs[digest];

    public void Put(byte[] content) => _blobs[Sha256Digest.Compute(content)] = content;

    public async ValueTask<BlobReference> PutAsync(Stream content, CancellationToken cancellationToken)
    {
        using var buffer = new MemoryStream();
        await content.CopyToAsync(buffer, cancellationToken).ConfigureAwait(false);
        byte[] bytes = buffer.ToArray();
        Put(bytes);
        return new BlobReference(Sha256Digest.Compute(bytes), bytes.Length);
    }

    public ValueTask<Stream> OpenReadAsync(Sha256Digest digest, CancellationToken cancellationToken) =>
        _blobs.TryGetValue(digest, out byte[]? bytes)
            ? ValueTask.FromResult<Stream>(new MemoryStream(bytes, writable: false))
            : throw new FileNotFoundException($"No blob {digest}.");

    public ValueTask<bool> ExistsAsync(Sha256Digest digest, CancellationToken cancellationToken) => ValueTask.FromResult(_blobs.ContainsKey(digest));
}
