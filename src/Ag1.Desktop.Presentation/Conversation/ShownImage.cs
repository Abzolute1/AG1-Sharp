using Ag1.Contracts.Ipc;
using Ag1.Domain.Primitives;

namespace Ag1.Desktop.Presentation.Conversation;

/// <summary>
/// An image in the transcript (images of 2026-12-04, D-P8-75): one the user attached, named by its blob. Its box is decided from the size
/// its message states before anything is read, so it is placed at its final height and never moves what is around it when its pixels
/// arrive. The pixels are the Host's (<c>image.read</c>), as a site's icon is: nothing in the desktop decodes an image.
/// </summary>
/// <param name="Name">Its file name, as the user attached it.</param>
/// <param name="Digest">Its blob.</param>
/// <param name="Width">Its width in pixels as it was sent.</param>
/// <param name="Height">Its height in pixels as it was sent.</param>
public sealed record ShownImage(string Name, Sha256Digest Digest, int Width, int Height)
{
    /// <summary>The widest a thumbnail in the transcript is drawn.</summary>
    public const double ThumbnailWidth = 200;

    /// <summary>The tallest a thumbnail in the transcript is drawn.</summary>
    public const double ThumbnailHeight = 140;

    /// <summary>How the Host is asked for it; null where none is reachable, and then its box stays empty with its name in words.</summary>
    public ImageReader? Reader { get; init; }

    /// <summary>The thumbnail's box: the image scaled down, never up, to fit <see cref="ThumbnailWidth"/> by <see cref="ThumbnailHeight"/>.</summary>
    public (double Width, double Height) Thumbnail => Fit(Width, Height, ThumbnailWidth, ThumbnailHeight);

    /// <summary>What a screen reader says of it.</summary>
    public string AccessibleName => "Image " + Name + ", " + Width.ToString(System.Globalization.CultureInfo.InvariantCulture) + " by "
        + Height.ToString(System.Globalization.CultureInfo.InvariantCulture) + " pixels";

    /// <summary><paramref name="width"/> by <paramref name="height"/> scaled down, never up, to fit the box, keeping its shape; never under 1.</summary>
    public static (double Width, double Height) Fit(double width, double height, double maxWidth, double maxHeight)
    {
        double scale = Math.Min(1.0, Math.Min(maxWidth / Math.Max(1, width), maxHeight / Math.Max(1, height)));
        return (Math.Max(1, Math.Round(width * scale)), Math.Max(1, Math.Round(height * scale)));
    }

    /// <summary>Its pixels at most <paramref name="maxSide"/> on a side, with its file when <paramref name="withFile"/>; null when it cannot be read now.</summary>
    public Task<ImageReadResultBody?> ReadAsync(int maxSide, bool withFile, CancellationToken cancellationToken) =>
        Reader is { } reader ? reader.ReadAsync(Digest, maxSide, withFile, cancellationToken) : Task.FromResult<ImageReadResultBody?>(null);
}
