using System.Runtime.InteropServices;
using System.Runtime.InteropServices.WindowsRuntime;
using Ag1.Contracts.Model;
using Ag1.Domain.Errors;
using Windows.Graphics.Imaging;
using Windows.Storage.Streams;

namespace Ag1.Host.Images;

/// <summary>
/// Images through Windows' own decoder and encoder (Windows Imaging Component, images of 2026-12-04): never executed, never fetched,
/// always bounded. An attached image is decoded once with its stated size checked first, turned the way its camera says, scaled into
/// <see cref="ImageLimits"/>, and encoded again: a PNG, GIF, WebP or BMP as a PNG, a JPEG as a JPEG, and a PNG that would be too large as a
/// JPEG. Encoding again drops everything but the pixels, so a photo's location and camera never reach a provider. A client is given an
/// image as pixels this class decoded, as it is given a site's icon.
/// </summary>
internal static class ImageCodec
{
    /// <summary>The longest side of the pixels a client is given.</summary>
    public const int MaxShownSide = 1600;

    private const float JpegQuality = 0.9f;

    /// <summary>
    /// The image to send for the file <paramref name="original"/> named <paramref name="name"/>: its media type, size and bytes.
    /// </summary>
    /// <exception cref="Ag1Exception"><see cref="ErrorCodes.PreconditionViolated"/>: it is not an image of a kind taken, or could not be read; the message says which in one sentence.</exception>
    /// <param name="original">The file.</param>
    /// <param name="name">Its name, for the sentence of a refusal.</param>
    /// <param name="maxSide">
    /// For a picture to show rather than to send (images out of 2026-12-05): the longest side it is kept at; absent, it fits
    /// <see cref="ImageLimits"/> as an image sent to a model.
    /// </param>
    public static async Task<(string MediaType, int Width, int Height, byte[] Bytes)> PrepareAsync(byte[] original, string name, int? maxSide = null)
    {
        ArgumentNullException.ThrowIfNull(original);
        string kind = ImageBytes.Sniff(original) ?? throw new Ag1Exception(ErrorCodes.PreconditionViolated, ImageWords.NotImage(name));
        try
        {
            Func<int, int, (int, int)> fit = maxSide is { } side ? (width, height) => Fit(width, height, side) : ImageLimits.Fitted;
            (int width, int height, byte[] pixels) = await DecodeAsync(original, fit).ConfigureAwait(false);
            string sent = string.Equals(kind, "image/jpeg", StringComparison.Ordinal) ? "image/jpeg" : "image/png";
            byte[] bytes = await EncodeAsync(pixels, width, height, sent).ConfigureAwait(false);
            if (bytes.Length > ImageLimits.MaxSentBytes && string.Equals(sent, "image/png", StringComparison.Ordinal))
            {
                (sent, bytes) = ("image/jpeg", await EncodeAsync(pixels, width, height, "image/jpeg").ConfigureAwait(false));
            }

            return bytes.Length > ImageLimits.MaxSentBytes ? throw new Ag1Exception(ErrorCodes.PreconditionViolated, ImageWords.Unreadable(name)) : (sent, width, height, bytes);
        }
        catch (Exception unreadable) when (unreadable is COMException or ArgumentException or InvalidOperationException)
        {
            throw new Ag1Exception(ErrorCodes.PreconditionViolated, ImageWords.Unreadable(name), unreadable);
        }
    }

    /// <summary>
    /// The pixels of the PNG or JPEG <paramref name="encoded"/>, scaled to fit <paramref name="maxSide"/>: premultiplied BGRA, as a client
    /// draws them; null when it cannot be read.
    /// </summary>
    public static async Task<(int Width, int Height, byte[] Pixels)?> PixelsAsync(byte[] encoded, int maxSide)
    {
        ArgumentNullException.ThrowIfNull(encoded);
        if (ImageBytes.Sniff(encoded) is not ("image/png" or "image/jpeg"))
        {
            return null;
        }

        int side = Math.Clamp(maxSide, 16, MaxShownSide);
        try
        {
            return await DecodeAsync(encoded, (width, height) => Fit(width, height, side), premultiplied: true).ConfigureAwait(false);
        }
        catch (Exception unreadable) when (unreadable is COMException or ArgumentException or InvalidOperationException or Ag1Exception)
        {
            return null;
        }
    }

    /// <summary><paramref name="width"/> by <paramref name="height"/> scaled down to fit <paramref name="side"/>, keeping its shape.</summary>
    public static (int Width, int Height) Fit(int width, int height, int side)
    {
        double scale = Math.Min(1.0, (double)side / Math.Max(width, height));
        return (Math.Max(1, (int)Math.Floor(width * scale)), Math.Max(1, (int)Math.Floor(height * scale)));
    }

    /// <summary>
    /// Decodes the first frame of <paramref name="bytes"/>, turned as its orientation says, at the size <paramref name="fit"/> gives for
    /// its upright size; refuses one that states more than <see cref="ImageLimits.MaxSourcePixels"/> before decoding any pixel.
    /// </summary>
    internal static async Task<(int Width, int Height, byte[] Pixels)> DecodeAsync(byte[] bytes, Func<int, int, (int, int)> fit, bool premultiplied = false)
    {
        using var source = new InMemoryRandomAccessStream();
        await source.WriteAsync(bytes.AsBuffer());
        source.Seek(0);
        BitmapDecoder decoder = await BitmapDecoder.CreateAsync(source);
        int upright = (int)decoder.OrientedPixelWidth, uprightHeight = (int)decoder.OrientedPixelHeight;
        if (upright <= 0 || uprightHeight <= 0 || (long)upright * uprightHeight > ImageLimits.MaxSourcePixels)
        {
            throw new InvalidOperationException("The image states a size no attached image may have.");
        }

        (int width, int height) = fit(upright, uprightHeight);
        bool turned = decoder.OrientedPixelWidth != decoder.PixelWidth;
        var transform = new BitmapTransform
        {
            ScaledWidth = (uint)(turned ? height : width),
            ScaledHeight = (uint)(turned ? width : height),
            InterpolationMode = BitmapInterpolationMode.Fant,
        };
        PixelDataProvider data = await decoder.GetPixelDataAsync(
            BitmapPixelFormat.Bgra8,
            premultiplied ? BitmapAlphaMode.Premultiplied : BitmapAlphaMode.Straight,
            transform,
            ExifOrientationMode.RespectExifOrientation,
            ColorManagementMode.ColorManageToSRgb);
        byte[] pixels = data.DetachPixelData();
        return pixels.Length == (long)width * height * 4 ? (width, height, pixels) : throw new InvalidOperationException("The decoder gave pixels of another size.");
    }

    /// <summary>Encode upright straight BGRA pixels, omitting metadata and auxiliary frames.</summary>
    internal static async Task<byte[]> EncodeAsync(byte[] pixels, int width, int height, string mediaType)
    {
        bool jpeg = string.Equals(mediaType, "image/jpeg", StringComparison.Ordinal);
        using var target = new InMemoryRandomAccessStream();
        BitmapEncoder encoder = jpeg
            ? await BitmapEncoder.CreateAsync(BitmapEncoder.JpegEncoderId, target, [new("ImageQuality", new BitmapTypedValue(JpegQuality, Windows.Foundation.PropertyType.Single))])
            : await BitmapEncoder.CreateAsync(BitmapEncoder.PngEncoderId, target);
        encoder.SetPixelData(BitmapPixelFormat.Bgra8, jpeg ? BitmapAlphaMode.Ignore : BitmapAlphaMode.Straight, (uint)width, (uint)height, 96, 96, pixels);
        await encoder.FlushAsync();
        byte[] encoded = new byte[target.Size];
        target.Seek(0);
        await target.ReadAsync(encoded.AsBuffer(), (uint)encoded.Length, InputStreamOptions.None);
        return encoded;
    }
}
