using System.Runtime.CompilerServices;
using Ag1.Contracts.Model;
using Ag1.Domain.Errors;
using Ag1.Domain.Ports;
using Ag1.Domain.Providers;

namespace Ag1.Host.Images;

/// <summary>
/// Gives the images of a request their bytes just before it leaves (images of 2026-12-04, D-P8-75): a message and its records name an
/// image by its blob, and only the request on its way to the provider holds the pixels. A model the Host knows cannot see gets each
/// image as the stated placeholder its adapter writes for an image with no bytes, so an image is never dropped in silence and never sent
/// as text; so does an image whose blob is missing or is not the PNG or JPEG it names. The requests the Kernel digests, journals and
/// replays are unchanged by this.
/// </summary>
internal sealed class ImageFeed(IModelProvider<ModelRequest, ModelEvent> inner, IBlobStore blobs, Func<ProviderProfile, bool?> vision)
    : IModelProvider<ModelRequest, ModelEvent>
{
    /// <inheritdoc />
    public async IAsyncEnumerable<ModelEvent> StreamAsync(ModelRequest request, ProviderProfile profile, [EnumeratorCancellation] CancellationToken cancellationToken)
    {
        ModelRequest fed = await FeedAsync(request, vision(profile) != false, cancellationToken).ConfigureAwait(false);
        await foreach (ModelEvent one in inner.StreamAsync(fed, profile, cancellationToken).ConfigureAwait(false))
        {
            yield return one;
        }
    }

    /// <summary><paramref name="request"/> with its images' bytes filled when <paramref name="sees"/>; as it is when it has no image or the model cannot see.</summary>
    internal async Task<ModelRequest> FeedAsync(ModelRequest request, bool sees, CancellationToken cancellationToken)
    {
        if (!sees || !request.Messages.Any(static message => message is UserMessage { Images.Count: > 0 } or ToolResultMessage { Images.Count: > 0 }))
        {
            return request;
        }

        var messages = new List<ModelMessage>(request.Messages.Count);
        foreach (ModelMessage message in request.Messages)
        {
            // The pictures of tool results are filled as the user's images are (row D-P8-106).
            messages.Add(message switch
            {
                UserMessage { Images: { Count: > 0 } images } user => user with { Images = await FillAsync(images, cancellationToken).ConfigureAwait(false) },
                ToolResultMessage { Images: { Count: > 0 } images } result => result with { Images = await FillAsync(images, cancellationToken).ConfigureAwait(false) },
                _ => message,
            });
        }

        return request with { Messages = messages };
    }

    private async Task<IReadOnlyList<ImagePart>> FillAsync(IReadOnlyList<ImagePart> images, CancellationToken cancellationToken)
    {
        var filled = new List<ImagePart>(images.Count);
        foreach (ImagePart image in images)
        {
            filled.Add(image.Filled(await ReadAsync(blobs, image, ImageLimits.MaxSentBytes, cancellationToken).ConfigureAwait(false)));
        }

        return filled;
    }

    /// <summary>The bytes of <paramref name="image"/>'s blob; none when it is missing, too large, or not the kind of image it names.</summary>
    internal static async Task<ReadOnlyMemory<byte>> ReadAsync(IBlobStore blobs, ImagePart image, long limit, CancellationToken cancellationToken)
    {
        try
        {
            if (!await blobs.ExistsAsync(image.Digest, cancellationToken).ConfigureAwait(false))
            {
                return ReadOnlyMemory<byte>.Empty;
            }

            Stream stored = await blobs.OpenReadAsync(image.Digest, cancellationToken).ConfigureAwait(false);
            await using (stored.ConfigureAwait(false))
            {
                byte[]? bytes = await ImageBytes.ReadAtMostAsync(stored, limit, cancellationToken).ConfigureAwait(false);
                return bytes is not null && string.Equals(ImageBytes.Sniff(bytes), image.MediaType, StringComparison.Ordinal) ? bytes : ReadOnlyMemory<byte>.Empty;
            }
        }
        catch (Exception unreadable) when (unreadable is IOException or BlobException)
        {
            return ReadOnlyMemory<byte>.Empty;
        }
    }
}
