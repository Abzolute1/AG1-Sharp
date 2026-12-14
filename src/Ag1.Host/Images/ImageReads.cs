using Ag1.Contracts.Ipc;
using Ag1.Contracts.Model;
using Ag1.Domain.Errors;
using Ag1.Domain.Ids;
using Ag1.Domain.Ports;
using Ag1.Host.Providers;

namespace Ag1.Host.Images;

/// <summary>
/// <c>image.read</c> (images of 2026-12-04, D-P8-75): an image the session's messages name, read from the blob store, which holds only
/// PNG and JPEG images the Host itself encoded or checked, decoded by <see cref="ImageCodec"/> within its limits.
/// </summary>
internal sealed class ImageReads(IBlobStore blobs)
{
    /// <summary>The most bytes given back as a file: well inside one frame once in base64.</summary>
    public const int MaxFileBytes = 8 * 1024 * 1024;

    /// <summary>The name of <paramref name="session"/>'s model when the Host knows it cannot see images; null when it can or is not known.</summary>
    public static string? Blind(ModelCatalog catalog, SessionId session)
    {
        ArgumentNullException.ThrowIfNull(catalog);
        if (catalog.For(session).Profile is not { } profile || catalog.VisionOf(profile) != false)
        {
            return null;
        }

        return catalog.View().FactsOf(profile.Id).Model?.Facts.DisplayName ?? profile.Model;
    }

    /// <summary>The image <paramref name="request"/> names, as pixels that fit its side, and its bytes when asked.</summary>
    /// <exception cref="Ag1Exception"><see cref="ErrorCodes.EntityNotFound"/>: no such image is stored, or it cannot be shown.</exception>
    public async Task<ImageReadResultBody> ReadAsync(ImageReadBody request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        byte[]? bytes = null;
        if (await blobs.ExistsAsync(request.Digest, cancellationToken).ConfigureAwait(false))
        {
            Stream stored = await blobs.OpenReadAsync(request.Digest, cancellationToken).ConfigureAwait(false);
            await using (stored.ConfigureAwait(false))
            {
                bytes = await ImageBytes.ReadAtMostAsync(stored, ImageLimits.MaxSourceBytes, cancellationToken).ConfigureAwait(false);
            }
        }

        // A model's SVG drawing (images out of 2026-12-05) is given as its text alone, for the desktop's cleaner to draw: no pixels.
        if (bytes is not null && bytes.Length <= AnswerPictureWords.MaxSvgBytes && ImageBytes.Sniff(bytes) is null && ImageBytes.IsSvg(bytes))
        {
            return new ImageReadResultBody(0, 0, string.Empty, ImageBytes.SvgType, request.WithFile == true ? Convert.ToBase64String(bytes) : null);
        }

        string? kind = bytes is null ? null : ImageBytes.Sniff(bytes);
        if (bytes is null || kind is not ("image/png" or "image/jpeg") || await ImageCodec.PixelsAsync(bytes, request.MaxSide).ConfigureAwait(false) is not { } shown)
        {
            throw new Ag1Exception(ErrorCodes.EntityNotFound, "This image is not stored any more, or it cannot be shown.");
        }

        return new ImageReadResultBody(shown.Width, shown.Height, Convert.ToBase64String(shown.Pixels), kind, request.WithFile == true && bytes.Length <= MaxFileBytes ? Convert.ToBase64String(bytes) : null);
    }
}
