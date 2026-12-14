using System.Runtime.InteropServices.WindowsRuntime;
using Windows.Graphics.Imaging;
using Windows.Storage.Streams;

namespace Ag1.Host.Tests.Images;

/// <summary>Images made for the tests by Windows' own encoder, and a blob store in memory.</summary>
internal static class ImageSamples
{
    /// <summary>A <paramref name="width"/> by <paramref name="height"/> image in the format <paramref name="encoder"/> names, a gradient so it is not empty.</summary>
    public static async Task<byte[]> EncodeAsync(Guid encoder, int width, int height)
    {
        byte[] pixels = new byte[width * height * 4];
        for (int at = 0; at < pixels.Length; at += 4)
        {
            int pixel = at / 4;
            pixels[at] = (byte)(pixel % width);
            pixels[at + 1] = (byte)(pixel / width);
            pixels[at + 2] = 128;
            pixels[at + 3] = 255;
        }

        using var target = new InMemoryRandomAccessStream();
        BitmapEncoder made = await BitmapEncoder.CreateAsync(encoder, target);
        made.SetPixelData(BitmapPixelFormat.Bgra8, BitmapAlphaMode.Ignore, (uint)width, (uint)height, 96, 96, pixels);
        await made.FlushAsync();
        byte[] bytes = new byte[target.Size];
        target.Seek(0);
        await target.ReadAsync(bytes.AsBuffer(), (uint)bytes.Length, InputStreamOptions.None);
        return bytes;
    }

    /// <summary>
    /// Whether this process can decode the WebP <paramref name="webp"/>: Windows' WebP decoder is an installed extension, listed on a
    /// machine without always being one a process can create (WINCODEC_ERR_COMPONENTNOTFOUND).
    /// </summary>
    public static async Task<bool> WebpDecodesAsync(byte[] webp)
    {
        using var source = new InMemoryRandomAccessStream();
        await source.WriteAsync(webp.AsBuffer());
        source.Seek(0);
        try
        {
            BitmapDecoder decoder = await BitmapDecoder.CreateAsync(BitmapDecoder.WebpDecoderId, source);
            return decoder.PixelWidth > 0;
        }
        catch (System.Runtime.InteropServices.COMException missing) when (missing.HResult == unchecked((int)0x88982F8B))
        {
            return false;
        }
    }
}
