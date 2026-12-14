using System.Buffers.Binary;
using System.IO.Compression;

namespace Ag1.Tools.Web;

/// <summary>
/// The PNG decoder of the site icons (plan revision 76, design notes C21), in managed code: 8 or 16
/// bits of grey, grey and alpha, palette, truecolour, truecolour and alpha, not interlaced, every chunk's CRC checked.
/// </summary>
public static class PngDecoder
{
    /// <summary>The eight bytes every PNG starts with.</summary>
    public static readonly byte[] Signature = [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A];

    private static readonly uint[] CrcTable = BuildCrcTable();

    /// <summary>A PNG's size and RGBA pixels; null for a kind it does not read.</summary>
    public static (int, int, byte[])? Decode(ReadOnlySpan<byte> bytes) => Decode(bytes, SiteIcon.MaxSide);

    /// <summary>A PNG's size and RGBA pixels; null for a kind it does not read or a side longer than <paramref name="maxSide"/>.</summary>
    public static (int, int, byte[])? Decode(ReadOnlySpan<byte> bytes, int maxSide)
    {
        int at = Signature.Length;
        int width = 0, height = 0, depth = 0, type = -1;
        byte[]? palette = null;
        byte[]? transparency = null;
        using var compressed = new MemoryStream();
        bool ended = false;
        while (at + 12 <= bytes.Length && !ended)
        {
            int length = BinaryPrimitives.ReadInt32BigEndian(bytes[at..]);
            if (length < 0 || at + 12 + length > bytes.Length)
            {
                return null;
            }

            ReadOnlySpan<byte> typeAndData = bytes.Slice(at + 4, 4 + length);
            if (Crc(typeAndData) != BinaryPrimitives.ReadUInt32BigEndian(bytes[(at + 8 + length)..]))
            {
                return null;
            }

            ReadOnlySpan<byte> data = typeAndData[4..];
            switch (System.Text.Encoding.ASCII.GetString(typeAndData[..4]))
            {
                case "IHDR" when length == 13:
                    width = BinaryPrimitives.ReadInt32BigEndian(data);
                    height = BinaryPrimitives.ReadInt32BigEndian(data[4..]);
                    (depth, type) = (data[8], data[9]);
                    if (data[10] != 0 || data[11] != 0 || data[12] != 0)
                    {
                        return null;
                    }

                    break;
                case "PLTE" when length % 3 == 0 && length <= 768:
                    palette = data.ToArray();
                    break;
                case "tRNS" when length <= 256:
                    transparency = data.ToArray();
                    break;
                case "IDAT":
                    compressed.Write(data);
                    break;
                case "IEND":
                    ended = true;
                    break;
            }

            at += 12 + length;
        }

        if (width < 1 || width > maxSide || height < 1 || height > maxSide || !ended || !Supported(type, depth) || (type == 3 && palette is null))
        {
            return null;
        }

        compressed.Position = 0;
        return (width, height, PngPixels(compressed, width, height, depth, type, palette, transparency));
    }

    /// <summary>The pixels of a PNG from its inflated rows, each unfiltered against the row above it.</summary>
    private static byte[] PngPixels(MemoryStream compressed, int width, int height, int depth, int type, byte[]? palette, byte[]? transparency)
    {
        int channels = type switch { 0 => 1, 2 => 3, 3 => 1, 4 => 2, _ => 4 };
        int bitsPerPixel = channels * depth;
        int rowBytes = ((width * bitsPerPixel) + 7) / 8;
        int step = Math.Max(1, bitsPerPixel / 8);
        var raw = new byte[height * (rowBytes + 1)];
        using (var inflate = new ZLibStream(compressed, CompressionMode.Decompress))
        {
            inflate.ReadExactly(raw);
        }

        var rgba = new byte[width * height * 4];
        var previous = new byte[rowBytes];
        var current = new byte[rowBytes];
        for (int row = 0; row < height; row++)
        {
            int filter = raw[row * (rowBytes + 1)];
            Array.Copy(raw, (row * (rowBytes + 1)) + 1, current, 0, rowBytes);
            Unfilter(filter, current, previous, step);
            for (int x = 0; x < width; x++)
            {
                Pixel(current, x, type, depth, palette, transparency, rgba.AsSpan(((row * width) + x) * 4, 4));
            }

            (previous, current) = (current, previous);
        }

        return rgba;
    }

    private static bool Supported(int type, int depth) => type switch
    {
        0 => depth is 1 or 2 or 4 or 8 or 16,
        3 => depth is 1 or 2 or 4 or 8,
        2 or 4 or 6 => depth is 8 or 16,
        _ => false,
    };

    private static void Unfilter(int filter, byte[] line, byte[] above, int step)
    {
        for (int index = 0; index < line.Length; index++)
        {
            int left = index >= step ? line[index - step] : 0;
            int up = above[index];
            int corner = index >= step ? above[index - step] : 0;
            line[index] = filter switch
            {
                0 => line[index],
                1 => (byte)(line[index] + left),
                2 => (byte)(line[index] + up),
                3 => (byte)(line[index] + ((left + up) / 2)),
                4 => (byte)(line[index] + Paeth(left, up, corner)),
                _ => throw new InvalidDataException("A row of the image has an unknown filter."),
            };
        }
    }

    private static int Paeth(int left, int up, int corner)
    {
        int estimate = left + up - corner;
        int toLeft = Math.Abs(estimate - left), toUp = Math.Abs(estimate - up), toCorner = Math.Abs(estimate - corner);
        return toLeft <= toUp && toLeft <= toCorner ? left : toUp <= toCorner ? up : corner;
    }

    private static void Pixel(byte[] line, int x, int type, int depth, byte[]? palette, byte[]? transparency, Span<byte> into)
    {
        switch (type)
        {
            case 0:
                int grey = depth == 16 ? line[x * 2] : Scale8(Sample(line, x, depth), depth);
                int raw = depth == 16 ? (line[x * 2] << 8) | line[(x * 2) + 1] : Sample(line, x, depth);
                bool clear = transparency is { Length: >= 2 } t && ((t[0] << 8) | t[1]) == raw;
                (into[0], into[1], into[2], into[3]) = ((byte)grey, (byte)grey, (byte)grey, clear ? (byte)0 : (byte)255);
                break;
            case 3:
                int index = Sample(line, x, depth);
                if ((index * 3) + 2 >= palette!.Length)
                {
                    throw new InvalidDataException("A pixel names a colour the palette does not have.");
                }

                (into[0], into[1], into[2]) = (palette[index * 3], palette[(index * 3) + 1], palette[(index * 3) + 2]);
                into[3] = transparency is not null && index < transparency.Length ? transparency[index] : (byte)255;
                break;
            case 2:
                int s = depth / 8;
                (into[0], into[1], into[2], into[3]) = (line[x * 3 * s], line[((x * 3) + 1) * s], line[((x * 3) + 2) * s], 255);
                if (depth == 8 && transparency is { Length: 6 } key && key[1] == into[0] && key[3] == into[1] && key[5] == into[2])
                {
                    into[3] = 0;
                }

                break;
            case 4:
                int g = depth / 8;
                (into[0], into[1], into[2], into[3]) = (line[x * 2 * g], line[x * 2 * g], line[x * 2 * g], line[((x * 2) + 1) * g]);
                break;
            default:
                int c = depth / 8;
                (into[0], into[1], into[2], into[3]) = (line[x * 4 * c], line[((x * 4) + 1) * c], line[((x * 4) + 2) * c], line[((x * 4) + 3) * c]);
                break;
        }
    }

    /// <summary>The sample of <paramref name="bits"/> bits at pixel <paramref name="x"/> of a packed row, most significant first.</summary>
    internal static int Sample(ReadOnlySpan<byte> line, int x, int bits)
    {
        if (bits == 8)
        {
            return line[x];
        }

        int bit = x * bits;
        return (line[bit / 8] >> (8 - bits - (bit % 8))) & ((1 << bits) - 1);
    }

    private static int Scale8(int value, int bits) => bits == 8 ? value : value * 255 / ((1 << bits) - 1);

    private static uint Crc(ReadOnlySpan<byte> data)
    {
        uint crc = 0xFFFFFFFF;
        foreach (byte value in data)
        {
            crc = CrcTable[(crc ^ value) & 0xFF] ^ (crc >> 8);
        }

        return crc ^ 0xFFFFFFFF;
    }

    private static uint[] BuildCrcTable()
    {
        var table = new uint[256];
        for (uint n = 0; n < 256; n++)
        {
            uint c = n;
            for (int k = 0; k < 8; k++)
            {
                c = (c & 1) != 0 ? 0xEDB88320 ^ (c >> 1) : c >> 1;
            }

            table[n] = c;
        }

        return table;
    }
}
