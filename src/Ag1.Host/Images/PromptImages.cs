using Ag1.Contracts.Model;
using Ag1.Contracts.Tools;
using Ag1.Domain.Errors;
using Ag1.Domain.Ports;
using Ag1.Domain.Primitives;

namespace Ag1.Host.Images;

/// <summary>
/// Images attached to a prompt (images of 2026-12-04, D-P8-75): each file whose first bytes are a PNG, JPEG, GIF, WebP or BMP is read whole
/// (at most <see cref="ImageLimits.MaxSourceBytes"/>), prepared by <see cref="ImageCodec"/>, and stored in the blob store twice, as the
/// user gave it and as the model is sent it; the prompt gets one line naming both (<see cref="AttachedImageBlocks"/>). The pixels are
/// stored once, whatever number of requests later show them.
/// </summary>
internal sealed class PromptImages(IBlobStore blobs)
{
    /// <summary>Whether the file <paramref name="open"/> gives is an image: its first bytes say so. The stream is left where it began.</summary>
    public static async Task<bool> IsImageAsync(Stream open, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(open);
        byte[] head = new byte[Contracts.Model.ImageSignature.Length];
        int read = await open.ReadAtLeastAsync(head, head.Length, throwOnEndOfStream: false, cancellationToken).ConfigureAwait(false);
        open.Seek(0, SeekOrigin.Begin);
        return ImageBytes.Sniff(head.AsSpan(0, read)) is not null;
    }

    /// <summary>The prompt line of the image <paramref name="open"/> gives, named <paramref name="name"/>, after both its blobs are stored.</summary>
    /// <exception cref="Ag1Exception"><see cref="ErrorCodes.PreconditionViolated"/>: too large, not an image of a kind taken, or unreadable; said in one sentence.</exception>
    public async Task<string> LineAsync(Stream open, string name, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(open);
        if (open.CanSeek && open.Length > ImageLimits.MaxSourceBytes)
        {
            throw new Ag1Exception(ErrorCodes.PreconditionViolated, ImageWords.TooLarge(name));
        }

        byte[] original = await ImageBytes.ReadAtMostAsync(open, ImageLimits.MaxSourceBytes, cancellationToken).ConfigureAwait(false)
            ?? throw new Ag1Exception(ErrorCodes.PreconditionViolated, ImageWords.TooLarge(name));
        (string mediaType, int width, int height, byte[] sent) = await ImageCodec.PrepareAsync(original, name).ConfigureAwait(false);
        Sha256Digest kept = await StoreAsync(original, cancellationToken).ConfigureAwait(false);
        Sha256Digest digest = await StoreAsync(sent, cancellationToken).ConfigureAwait(false);
        return AttachedImageBlocks.Line(new ImagePart(AttachedImageBlocks.Safe(name), mediaType, digest, width, height), kept);
    }

    private async Task<Sha256Digest> StoreAsync(byte[] bytes, CancellationToken cancellationToken)
    {
        using var content = new MemoryStream(bytes, writable: false);
        return (await blobs.PutAsync(content, cancellationToken).ConfigureAwait(false)).Digest;
    }
}
