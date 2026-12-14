using Ag1.Desktop.Presentation.Conversation;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Media;

namespace Ag1.Desktop.Views.Transcript;

/// <summary>
/// A picture shown in the transcript (images of 2026-12-04): an image the user attached, or a drawing a model wrote. Its size is
/// known before it is drawn; <paramref name="DrawAsync"/> gives it at most a side's pixels, and <paramref name="FileAsync"/> its file.
/// </summary>
/// <param name="Name">What it is called, as its dialog's title and a saved file's suggested name.</param>
/// <param name="Width">Its width in pixels.</param>
/// <param name="Height">Its height in pixels.</param>
/// <param name="DrawAsync">It drawn at most the given side; null when it cannot be now.</param>
/// <param name="FileAsync">Its file, as it is copied or saved; null when it cannot be read now.</param>
internal sealed record Picture(string Name, double Width, double Height, Func<int, Task<ImageSource?>> DrawAsync, Func<Task<PictureFile?>> FileAsync)
{
    private const int MostKept = 48;

    /// <summary>What copy puts on the clipboard, when it is not its file: a drawing goes as the picture it is drawn as.</summary>
    public Func<Task<PictureFile?>>? ClipboardAsync { get; init; }

    /// <summary>What is laid over it in a box of the given width and height, such as a drawing's text (D-P8-82); null for nothing.</summary>
    public Func<double, double, FrameworkElement?>? Layer { get; init; }

    /// <summary>
    /// The key of the brush it is shown on, filling its box exactly in a code block's corners, such as a drawing's light surface
    /// (D-P8-82); null for the control ground an attached image is shown on.
    /// </summary>
    public string? Surface { get; init; }
    private static readonly Dictionary<(Ag1.Domain.Primitives.Sha256Digest, int), ImageSource> Kept = [];
    private static readonly Queue<(Ag1.Domain.Primitives.Sha256Digest, int)> KeptOrder = new();

    /// <summary>
    /// An image the user attached, read from the Host by its blob. The last few drawn are kept, so a thumbnail scrolled out of view and
    /// back is drawn at once and not read again.
    /// </summary>
    public static Picture Of(ShownImage image)
    {
        ArgumentNullException.ThrowIfNull(image);
        return new Picture(image.Name, image.Width, image.Height, side => DrawnAsync(image, side), () => FileOfAsync(image));
    }

    private static async Task<ImageSource?> DrawnAsync(ShownImage image, int side)
    {
        if (Kept.TryGetValue((image.Digest, side), out ImageSource? kept))
        {
            return kept;
        }

        if (await image.ReadAsync(side, withFile: false, CancellationToken.None).ConfigureAwait(true) is not { } read
            || Pictures.Bitmap(read.Width, read.Height, Convert.FromBase64String(read.Pixels)) is not { } drawn)
        {
            return null;
        }

        if (Kept.TryAdd((image.Digest, side), drawn))
        {
            KeptOrder.Enqueue((image.Digest, side));
            if (KeptOrder.Count > MostKept)
            {
                _ = Kept.Remove(KeptOrder.Dequeue());
            }
        }

        return drawn;
    }

    private static async Task<PictureFile?> FileOfAsync(ShownImage image) =>
        await image.ReadAsync(1, withFile: true, CancellationToken.None).ConfigureAwait(true) is { File: { } file } read
            ? string.Equals(read.MediaType, "image/jpeg", StringComparison.Ordinal)
                ? new PictureFile(Convert.FromBase64String(file), ".jpg", "JPEG image")
                : new PictureFile(Convert.FromBase64String(file), ".png", "PNG image")
            : null;
}
