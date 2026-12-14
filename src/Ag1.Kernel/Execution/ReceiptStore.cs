using System.Text;
using Ag1.Contracts.Tools;
using Ag1.Domain.Ports;
using Ag1.Domain.Primitives;

namespace Ag1.Kernel.Execution;

/// <summary>Reads receipts and the text of output streams back from the blob store by their digests.</summary>
internal static class ReceiptStore
{
    /// <summary>The bytes of a blob.</summary>
    public static async Task<byte[]> ReadAsync(IBlobStore blobs, Sha256Digest digest, CancellationToken cancellationToken)
    {
        Stream content = await blobs.OpenReadAsync(digest, cancellationToken).ConfigureAwait(false);
        await using (content.ConfigureAwait(false))
        {
            using var buffer = new MemoryStream();
            await content.CopyToAsync(buffer, cancellationToken).ConfigureAwait(false);
            return buffer.ToArray();
        }
    }

    /// <summary>The receipt stored under <paramref name="digest"/>.</summary>
    public static async Task<ToolReceipt> LoadAsync(IBlobStore blobs, Sha256Digest digest, CancellationToken cancellationToken) =>
        ToolReceiptCodec.Decode(await ReadAsync(blobs, digest, cancellationToken).ConfigureAwait(false));

    /// <summary>The whole text of one of a receipt's output streams; null when the receipt has no such stream.</summary>
    public static async Task<string?> ReadStreamTextAsync(IBlobStore blobs, ToolReceipt receipt, string stream, CancellationToken cancellationToken) =>
        receipt.FindStream(stream) is { } summary
            ? Encoding.UTF8.GetString(await ReadAsync(blobs, summary.Sha256, cancellationToken).ConfigureAwait(false))
            : null;

    /// <summary>Stores bytes and returns their digest.</summary>
    public static async Task<BlobReference> StoreAsync(IBlobStore blobs, ReadOnlyMemory<byte> content)
    {
        using var stream = new MemoryStream(content.ToArray(), writable: false);
        return await blobs.PutAsync(stream, CancellationToken.None).ConfigureAwait(false);
    }
}
