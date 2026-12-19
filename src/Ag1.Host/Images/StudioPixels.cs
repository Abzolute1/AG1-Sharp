using System.Runtime.InteropServices;
using Ag1.Contracts.Ipc;
using Ag1.Domain.Errors;

namespace Ag1.Host.Images;

/// <summary>
/// Upright, straight BGRA pixels. Only the Host ever decodes files. Neither a provider nor the desktop receives the
/// original file, its additional frames or its camera, location, profile or text metadata.
/// </summary>
internal sealed record StudioPixels(int Width, int Height, byte[] Data)
{
    public const string Png = "image/png";

    public static async Task<ImageCanvasBody> OpenAsync(ImagePrepareBody request, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        (StudioPixels image, bool resized) = await FitAsync(request.File, original: true).ConfigureAwait(false);
        return await image.PreviewAsync(resized, cancellationToken).ConfigureAwait(false);
    }

    // A chat photo is a prepared JPEG or PNG. The chat and editor have different upper bounds.
    // Fit the upright pixels once, without first encoding a lossy JPEG a second time.
    internal static async Task<(StudioPixels Pixels, bool Resized)> FitAsync(ReadOnlyMemory<byte> file, bool original = false)
    {
        bool resized = false;
        StudioPixels image = await DecodeAsync(file.ToArray(), (width, height) =>
        {
            double scale = Math.Min((double)ImageStudio.MaxSide / Math.Max(width, height),
                Math.Sqrt((double)ImageStudio.MaxPixels / ((long)width * height)));
            resized = scale < 1;
            return resized ? (Math.Max(1, (int)(width * scale)), Math.Max(1, (int)(height * scale))) : (width, height);
        }, original).ConfigureAwait(false);
        return (image, resized);
    }

    public static async Task<StudioPixels> DecodeAsync(byte[]? file, Func<int, int, (int Width, int Height)> fit, bool original = false)
    {
        if (file is not { Length: > 0 } || file.Length > (original ? ImageStudio.MaxImportBytes : ImageStudio.MaxFileBytes) || ImageBytes.Sniff(file) is null)
        {
            throw Invalid();
        }

        try
        {
            (int width, int height, byte[] pixels) = await ImageCodec.DecodeAsync(file, (w, h) =>
            {
                (int x, int y) = fit(w, h);
                return x is > 0 and <= ImageStudio.MaxSide && y is > 0 and <= ImageStudio.MaxSide && x * y <= ImageStudio.MaxPixels
                    ? (x, y) : throw Invalid();
            }).ConfigureAwait(false);
            return new StudioPixels(width, height, pixels);
        }
        catch (Exception ex) when (ex is COMException or ArgumentException or InvalidOperationException or IOException or OverflowException)
        {
            throw Invalid();
        }
    }

    /// <summary>Read a confirmed canvas at its exact dimensions. Never silently resize or rotate its mask.</summary>
    public static Task<StudioPixels> SourceAsync(byte[] png) =>
        ImageBytes.Sniff(png) is Png ? DecodeAsync(png, static (w, h) => (w, h)) : throw Invalid();

    public static Task<StudioPixels> OutputAsync(byte[] file, int width, int height) =>
        ImageBytes.Sniff(file) is Png or "image/jpeg" or "image/webp"
            ? DecodeAsync(file, (w, h) => w == width && h == height ? (w, h) : throw Invalid())
            : throw Invalid();

    public Task<byte[]> EncodeAsync() => ImageCodec.EncodeAsync(Data, Width, Height, Png);

    /// <summary>Use the same high-quality Windows resampler for the fit before editing and the crop afterwards.</summary>
    public async Task<StudioPixels> ResizeAsync(int width, int height)
    {
        if (width == Width && height == Height)
        {
            return this;
        }

        return await DecodeAsync(await EncodeAsync().ConfigureAwait(false), (_, _) => (width, height)).ConfigureAwait(false);
    }

    public async Task<ImageCanvasBody> PreviewAsync(bool resized, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        byte[] png = await EncodeAsync().ConfigureAwait(false);
        if (png.Length > ImageStudio.MaxFileBytes || await ImageCodec.PixelsAsync(png, ImageStudio.PreviewSide).ConfigureAwait(false) is not { } preview)
        {
            throw Invalid();
        }

        cancellationToken.ThrowIfCancellationRequested();
        return new ImageCanvasBody(Width, Height, png, preview.Width, preview.Height, preview.Pixels, resized);
    }

    private static Ag1Exception Invalid() =>
        new(ErrorCodes.ProviderResponseMalformed, "This image could not be opened at the requested size. Choose a valid PNG, JPEG, WebP or BMP picture.");
}
