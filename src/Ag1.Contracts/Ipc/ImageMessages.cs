using Ag1.Domain.Ids;
using Ag1.Domain.Primitives;

namespace Ag1.Contracts.Ipc;

/// <summary>
/// An image of a session for a client to show (images of 2026-12-04, D-P8-75): one the user attached or one a model made, read from the
/// blob store by the digest its message names and decoded by the Host, which gives pixels as it gives a site's icon. A client never
/// decodes an image itself.
/// </summary>
public static class ImageMethods
{
    /// <summary>Owner only: an image's pixels at a size that fits, and on request its stored PNG or JPEG bytes, to copy or save.</summary>
    public const string Read = "image.read";

    /// <summary>Owner only. Decode a chosen file into a metadata-free editing canvas on this PC.</summary>
    public const string Prepare = "image.prepare";

    /// <summary>Keep the first half of a large local photo until the owner sends the other half.</summary>
    public const string Stage = "image.stage";

    /// <summary>Owner only. Submit one explicitly requested creation or edit to the selected image provider.</summary>
    public const string Render = "image.render";
}

/// <summary><c>image.read</c>'s request.</summary>
/// <param name="SessionId">The session the image belongs to.</param>
/// <param name="Digest">The image's blob, as its message names it.</param>
/// <param name="MaxSide">The longest side the pixels may have, 16 to 1600; they are scaled down to fit and never up.</param>
/// <param name="WithFile">Whether to add the stored bytes, for copying or saving.</param>
public sealed record ImageReadBody(SessionId SessionId, Sha256Digest Digest, int MaxSide, bool? WithFile = null);

/// <summary>
/// The answer to <c>image.read</c>. A model's SVG drawing (images out of 2026-12-05, row D-P8-110) has no pixels: it is given as its text
/// in <paramref name="File"/>, for the desktop's cleaner to draw, with width and height 0.
/// </summary>
/// <param name="Width">The pixels' width; 0 for a drawing.</param>
/// <param name="Height">The pixels' height; 0 for a drawing.</param>
/// <param name="Pixels">Premultiplied BGRA, row by row, in base64; empty for a drawing.</param>
/// <param name="MediaType"><c>image/png</c>, <c>image/jpeg</c> or <c>image/svg+xml</c>: what the stored bytes are.</param>
/// <param name="File">The stored bytes in base64, when they were asked for.</param>
public sealed record ImageReadResultBody(int Width, int Height, string Pixels, string MediaType, string? File = null);
