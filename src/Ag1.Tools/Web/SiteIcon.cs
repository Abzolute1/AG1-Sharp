using System.Buffers.Binary;
using Ag1.Tools.Data;

namespace Ag1.Tools.Web;

/// <summary>
/// A site's icon read from the bytes the icon service sent (plan revision 76, design notes C21), with
/// decoders of the tool host's own, in managed code: ICO holding PNG or bitmaps of 1, 4, 8, 24 or 32 bits, and PNG of 8 or
/// 16 bits (grey, grey and alpha, palette, truecolour, truecolour and alpha; not interlaced). The largest image is scaled
/// to <see cref="WebIcon.Size"/> square, premultiplied BGRA. Anything else, or anything malformed, is no icon.
/// </summary>
public static class SiteIcon
{
    /// <summary>The most bytes of an icon read.</summary>
    public const int MaxBytes = 64 * 1024;

    /// <summary>The largest side of an image decoded.</summary>
    public const int MaxSide = 256;


    /// <summary>The icon as <see cref="WebIcon.Bytes"/> bytes of premultiplied BGRA; null when it cannot be read.</summary>
    public static byte[]? Decode(ReadOnlySpan<byte> bytes) => Decode(bytes, WebIcon.Size, MaxBytes, MaxSide);

    /// <summary>
    /// The image as <paramref name="side"/> by <paramref name="side"/> pixels of premultiplied BGRA; null when it cannot be read, is longer
    /// than <paramref name="maxBytes"/> or has a side longer than <paramref name="maxSourceSide"/>. The logos of the MCP directory (D-P8-56).
    /// </summary>
    public static byte[]? Decode(ReadOnlySpan<byte> bytes, int side, int maxBytes, int maxSourceSide)
    {
        if (bytes.IsEmpty || bytes.Length > maxBytes || side is < 1 or > 256)
        {
            return null;
        }

        try
        {
            (int width, int height, byte[] rgba)? image = bytes.StartsWith(PngDecoder.Signature) ? PngDecoder.Decode(bytes, maxSourceSide) : Ico(bytes, maxSourceSide);
            return image is { } decoded && IsVisible(decoded.rgba) ? Scale(decoded.width, decoded.height, decoded.rgba, side) : null;
        }
        catch (Exception malformed) when (malformed is InvalidDataException or ArgumentException or OverflowException or IndexOutOfRangeException or EndOfStreamException)
        {
            return null;
        }
    }

    /// <summary>Whether any pixel can be seen: an icon wholly transparent is no icon.</summary>
    private static bool IsVisible(byte[] rgba)
    {
        for (int index = 3; index < rgba.Length; index += 4)
        {
            if (rgba[index] != 0)
            {
                return true;
            }
        }

        return false;
    }

    private static (int, int, byte[])? Ico(ReadOnlySpan<byte> bytes, int maxSide)
    {
        if (bytes.Length < 6 || BinaryPrimitives.ReadUInt16LittleEndian(bytes) != 0 || BinaryPrimitives.ReadUInt16LittleEndian(bytes[2..]) != 1)
        {
            return null;
        }

        int count = BinaryPrimitives.ReadUInt16LittleEndian(bytes[4..]);
        if (count is 0 or > 64 || bytes.Length < 6 + (16 * count))
        {
            return null;
        }

        int best = -1;
        (int Side, int Bits) chosen = (0, 0);
        for (int index = 0; index < count; index++)
        {
            ReadOnlySpan<byte> entry = bytes.Slice(6 + (16 * index), 16);
            int side = entry[0] == 0 ? 256 : entry[0];
            int bits = BinaryPrimitives.ReadUInt16LittleEndian(entry[6..]);
            if (side > chosen.Side || (side == chosen.Side && bits > chosen.Bits))
            {
                (best, chosen) = (index, (side, bits));
            }
        }

        ReadOnlySpan<byte> picked = bytes.Slice(6 + (16 * best), 16);
        long size = BinaryPrimitives.ReadUInt32LittleEndian(picked[8..]);
        long offset = BinaryPrimitives.ReadUInt32LittleEndian(picked[12..]);
        if (offset < 6 || size < 40 || offset + size > bytes.Length)
        {
            return null;
        }

        ReadOnlySpan<byte> image = bytes.Slice((int)offset, (int)size);
        return image.StartsWith(PngDecoder.Signature) ? PngDecoder.Decode(image, maxSide) : Bitmap(image, maxSide);
    }

    /// <summary>A bitmap of an ICO entry: its header, its palette, its colour rows bottom up, then its mask.</summary>
    private static (int, int, byte[])? Bitmap(ReadOnlySpan<byte> image, int maxSide)
    {
        int headerSize = BinaryPrimitives.ReadInt32LittleEndian(image);
        int width = BinaryPrimitives.ReadInt32LittleEndian(image[4..]);
        int doubled = BinaryPrimitives.ReadInt32LittleEndian(image[8..]);
        int bits = BinaryPrimitives.ReadUInt16LittleEndian(image[14..]);
        int compression = BinaryPrimitives.ReadInt32LittleEndian(image[16..]);
        int used = BinaryPrimitives.ReadInt32LittleEndian(image[32..]);
        int height = doubled / 2;
        if (headerSize is < 40 or > 1024 || width < 1 || width > maxSide || height < 1 || height > maxSide || compression is not (0 or 3) || bits is not (1 or 4 or 8 or 24 or 32))
        {
            return null;
        }

        int colours = bits <= 8 ? (used is > 0 and <= 256 ? used : 1 << bits) : 0;
        int paletteAt = headerSize + (compression == 3 && bits == 32 ? 12 : 0);
        int pixelsAt = paletteAt + (colours * 4);
        int stride = ((width * bits) + 31) / 32 * 4;
        int maskStride = (width + 31) / 32 * 4;
        bool hasMask = image.Length >= pixelsAt + (stride * height) + (maskStride * height);
        if (image.Length < pixelsAt + (stride * height))
        {
            return null;
        }

        var rgba = new byte[width * height * 4];
        bool anyAlpha = false;
        for (int row = 0; row < height; row++)
        {
            ReadOnlySpan<byte> line = image.Slice(pixelsAt + (stride * (height - 1 - row)), stride);
            for (int x = 0; x < width; x++)
            {
                int at = ((row * width) + x) * 4;
                if (bits == 32)
                {
                    (rgba[at], rgba[at + 1], rgba[at + 2], rgba[at + 3]) = (line[(x * 4) + 2], line[(x * 4) + 1], line[x * 4], line[(x * 4) + 3]);
                    anyAlpha |= line[(x * 4) + 3] != 0;
                }
                else if (bits == 24)
                {
                    (rgba[at], rgba[at + 1], rgba[at + 2], rgba[at + 3]) = (line[(x * 3) + 2], line[(x * 3) + 1], line[x * 3], 255);
                }
                else
                {
                    int index = PngDecoder.Sample(line, x, bits);
                    if (index >= colours)
                    {
                        return null;
                    }

                    int entry = paletteAt + (index * 4);
                    (rgba[at], rgba[at + 1], rgba[at + 2], rgba[at + 3]) = (image[entry + 2], image[entry + 1], image[entry], 255);
                }
            }
        }

        // The mask makes pixels transparent, unless a 32-bit image carries alpha of its own.
        if (hasMask && !(bits == 32 && anyAlpha))
        {
            ApplyMask(image[(pixelsAt + (stride * height))..], maskStride, width, height, rgba);
        }

        return (width, height, rgba);
    }

    /// <summary>A bitmap's mask, its rows bottom up, one bit a pixel: a set bit makes the pixel transparent.</summary>
    private static void ApplyMask(ReadOnlySpan<byte> mask, int maskStride, int width, int height, byte[] rgba)
    {
        for (int row = 0; row < height; row++)
        {
            ReadOnlySpan<byte> line = mask.Slice(maskStride * (height - 1 - row), maskStride);
            for (int x = 0; x < width; x++)
            {
                rgba[(((row * width) + x) * 4) + 3] = PngDecoder.Sample(line, x, 1) == 1 ? (byte)0 : (byte)255;
            }
        }
    }

    /// <summary>
    /// The image scaled to <paramref name="side"/> square, its proportions kept and centred on a clear ground: each pixel the mean of the
    /// pixels its square covers, premultiplied BGRA.
    /// </summary>
    private static byte[] Scale(int width, int height, byte[] rgba, int side)
    {
        var icon = new byte[side * side * 4];
        int across = width >= height ? side : Math.Max(1, (int)((long)side * width / height));
        int down = height >= width ? side : Math.Max(1, (int)((long)side * height / width));
        int left = (side - across) / 2, top = (side - down) / 2;
        for (int y = 0; y < down; y++)
        {
            int y0 = y * height / down, y1 = Math.Max(y0 + 1, (y + 1) * height / down);
            for (int x = 0; x < across; x++)
            {
                int x0 = x * width / across, x1 = Math.Max(x0 + 1, (x + 1) * width / across);
                long r = 0, g = 0, b = 0, a = 0;
                for (int sy = y0; sy < y1; sy++)
                {
                    for (int sx = x0; sx < x1; sx++)
                    {
                        int at = ((sy * width) + sx) * 4;
                        int alpha = rgba[at + 3];
                        r += rgba[at] * alpha;
                        g += rgba[at + 1] * alpha;
                        b += rgba[at + 2] * alpha;
                        a += alpha;
                    }
                }

                long n = (long)(x1 - x0) * (y1 - y0);
                int to = (((y + top) * side) + x + left) * 4;
                icon[to] = (byte)(b / 255 / n);
                icon[to + 1] = (byte)(g / 255 / n);
                icon[to + 2] = (byte)(r / 255 / n);
                icon[to + 3] = (byte)(a / n);
            }
        }

        return icon;
    }
}
