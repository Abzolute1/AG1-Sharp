using System.Collections.Concurrent;
using Ag1.Domain.Ports;
using Ag1.Domain.Primitives;

namespace Ag1.Kernel.Tests.Context.Properties;

/// <summary>A blob store in memory, for the assembler's property tests: what was put is read back byte for byte.</summary>
internal sealed class MemoryBlobs : IBlobStore
{
    private readonly ConcurrentDictionary<Sha256Digest, byte[]> _blobs = new();

    /// <summary>Whether the store holds <paramref name="digest"/>.</summary>
    public bool Holds(Sha256Digest digest) => _blobs.ContainsKey(digest);

    /// <summary>The bytes stored under <paramref name="digest"/>.</summary>
    public byte[] Read(Sha256Digest digest) => _blobs[digest];

    /// <summary>Puts bytes that are known: what a pending set of records holds.</summary>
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
