using System.Buffers.Binary;

namespace Ag1.Contracts.Model;

/// <summary>
/// What kind of image a file's first bytes say it is (images of 2026-12-04), as the Host takes an attached image and as the composer
/// shows one: PNG, JPEG, GIF, WebP or BMP. It reads only the signature; the Host's decoder decides whether the rest is an image.
/// </summary>
public static class ImageSignature
{
    /// <summary>How many first bytes are enough to tell.</summary>
    public const int Length = 32;

    /// <summary>The media type the signature of <paramref name="bytes"/> names; null for anything else.</summary>
    public static string? Of(ReadOnlySpan<byte> bytes)
    {
        if (bytes.StartsWith((ReadOnlySpan<byte>)[0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A]))
        {
            return "image/png";
        }

        if (bytes.StartsWith((ReadOnlySpan<byte>)[0xFF, 0xD8, 0xFF]))
        {
            return "image/jpeg";
        }

        if (bytes.StartsWith("GIF87a"u8) || bytes.StartsWith("GIF89a"u8))
        {
            return "image/gif";
        }

        if (bytes.Length >= 12 && bytes.StartsWith("RIFF"u8) && bytes[8..12].SequenceEqual("WEBP"u8))
        {
            return "image/webp";
        }

        // A bitmap, as Windows' clipboard gives a pasted picture: "BM", then a header whose size is one Windows writes.
        return bytes.Length >= 18 && bytes.StartsWith("BM"u8) && BinaryPrimitives.ReadUInt32LittleEndian(bytes[14..18]) is 12 or 40 or 52 or 56 or 108 or 124
            ? "image/bmp"
            : null;
    }
}
