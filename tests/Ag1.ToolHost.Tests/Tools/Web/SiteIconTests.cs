using System.Buffers.Binary;
using System.IO.Compression;
using System.Text;
using Ag1.Tools.Data;
using Ag1.Tools.Web;

namespace Ag1.ToolHost.Tests.Tools.Web;

/// <summary>
/// Site icons decoded in the tool host (plan revision 76, design notes C21): PNG and ICO of the kinds
/// sites serve become 32 by 32 premultiplied BGRA, and anything else, or anything malformed, becomes no icon. Every image
/// here is test data, written by the encoders below.
/// </summary>
public sealed class SiteIconTests
{
    [Theory]
    [InlineData(6, 8)]
    [InlineData(2, 8)]
    [InlineData(0, 8)]
    [InlineData(4, 8)]
    [InlineData(6, 16)]
    public void A_png_of_each_kind_scales_to_the_icon_size(int type, int depth)
    {
        byte[] png = Png(16, 16, type, depth, static (x, _) => x < 8 ? (255, 0, 0, 255) : (0, 0, 255, 128));

        byte[] icon = Assert.IsType<byte[]>(SiteIcon.Decode(png));

        Assert.Equal(WebIcon.Bytes, icon.Length);
        if (type is 2 or 6)
        {
            Assert.Equal((0, 0, 255, 255), Pixel(icon, 0, 0));
        }

        if (type == 6)
        {
            Assert.Equal((128, 0, 0, 128), Pixel(icon, 31, 31));
        }
    }

    [Fact]
    public void A_palette_png_with_transparency_keeps_its_clear_pixels_clear()
    {
        byte[] png = PalettePng(4, 4, palette: [255, 255, 255, 0, 128, 0], alpha: [0], index: static (x, _) => x < 2 ? 0 : 1);

        byte[] icon = Assert.IsType<byte[]>(SiteIcon.Decode(png));

        Assert.Equal((0, 0, 0, 0), Pixel(icon, 0, 0));
        Assert.Equal((0, 128, 0, 255), Pixel(icon, 31, 0));
    }

    [Fact]
    public void An_ico_holding_a_png_or_a_32_bit_bitmap_is_read_from_its_largest_image()
    {
        byte[] small = Bitmap32(16, static (_, _) => (0, 255, 0, 255));
        byte[] large = Png(32, 32, 6, 8, static (_, _) => (255, 0, 0, 255));

        byte[] icon = Assert.IsType<byte[]>(SiteIcon.Decode(Ico((16, 32, small), (32, 32, large))));

        Assert.Equal((0, 0, 255, 255), Pixel(icon, 5, 5));
    }

    [Fact]
    public void A_paletted_bitmap_takes_its_transparency_from_its_mask()
    {
        byte[] bitmap = Bitmap4(16, static (x, _) => x < 8 ? 1 : 2, masked: static (x, _) => x >= 8);

        byte[] icon = Assert.IsType<byte[]>(SiteIcon.Decode(Ico((16, 4, bitmap))));

        Assert.Equal((0, 0, 255, 255), Pixel(icon, 0, 0));
        Assert.Equal((0, 0, 0, 0), Pixel(icon, 31, 0));
    }

    [Fact]
    public void What_is_not_an_icon_or_is_malformed_is_no_icon()
    {
        byte[] good = Png(8, 8, 6, 8, static (_, _) => (1, 2, 3, 255));
        byte[] badCrc = (byte[])good.Clone();
        badCrc[30] ^= 0xFF;
        byte[] interlaced = Png(8, 8, 6, 8, static (_, _) => (1, 2, 3, 255), interlace: 1);
        byte[] huge = Png(300, 1, 6, 8, static (_, _) => (1, 2, 3, 255));
        byte[] clear = Png(8, 8, 6, 8, static (_, _) => (1, 2, 3, 0));

        Assert.NotNull(SiteIcon.Decode(good));
        Assert.Null(SiteIcon.Decode(badCrc));
        Assert.Null(SiteIcon.Decode(good.AsSpan(0, good.Length - 20)));
        Assert.Null(SiteIcon.Decode(interlaced));
        Assert.Null(SiteIcon.Decode(huge));
        Assert.Null(SiteIcon.Decode(clear));
        Assert.Null(SiteIcon.Decode("GIF89a\u0001\u0000\u0001\u0000"u8));
        Assert.Null(SiteIcon.Decode("<svg xmlns='http://www.w3.org/2000/svg'/>"u8));
        Assert.Null(SiteIcon.Decode([]));
        Assert.Null(SiteIcon.Decode(new byte[SiteIcon.MaxBytes + 1]));
        Assert.Null(SiteIcon.Decode([0, 0, 1, 0, 1, 0, 32, 32, 0, 0, 1, 0, 32, 0, 0xFF, 0xFF, 0xFF, 0x7F, 22, 0, 0, 0]));
    }

    [Fact]
    public void Random_bytes_after_a_signature_never_throw()
    {
        // A fixed sequence of its own, so that every run reads the same bytes.
        uint state = 76;
        for (int run = 0; run < 2_000; run++)
        {
            byte[] bytes = new byte[1 + (int)(Next(ref state) % 600)];
            for (int index = 0; index < bytes.Length; index++)
            {
                bytes[index] = (byte)Next(ref state);
            }
            if (run % 2 == 0 && bytes.Length > 8)
            {
                new byte[] { 0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A }.CopyTo(bytes, 0);
            }
            else if (bytes.Length > 6)
            {
                new byte[] { 0, 0, 1, 0, 1, 0 }.CopyTo(bytes, 0);
            }

            _ = SiteIcon.Decode(bytes);
        }
    }

    private static uint Next(ref uint state)
    {
        state ^= state << 13;
        state ^= state >> 17;
        state ^= state << 5;
        return state;
    }

    private static (int B, int G, int R, int A) Pixel(byte[] icon, int x, int y)
    {
        int at = ((y * WebIcon.Size) + x) * 4;
        return (icon[at], icon[at + 1], icon[at + 2], icon[at + 3]);
    }

    /// <summary>A PNG of the given colour type and depth, each pixel from <paramref name="colour"/> as RGBA.</summary>
    private static byte[] Png(int width, int height, int type, int depth, Func<int, int, (int R, int G, int B, int A)> colour, int interlace = 0)
    {
        int channels = type switch { 0 => 1, 2 => 3, 4 => 2, _ => 4 };
        int sample = depth / 8;
        using var rows = new MemoryStream();
        byte[]? previous = null;
        for (int y = 0; y < height; y++)
        {
            rows.WriteByte((byte)(y % 5));
            byte[] line = new byte[width * channels * sample];
            for (int x = 0; x < width; x++)
            {
                (int r, int g, int b, int a) = colour(x, y);
                int[] values = type switch { 0 => [r], 2 => [r, g, b], 4 => [r, a], _ => [r, g, b, a] };
                for (int c = 0; c < channels; c++)
                {
                    line[((x * channels) + c) * sample] = (byte)values[c];
                }
            }

            rows.Write(Filter(y % 5, line, channels * sample, previous));
            previous = line;
        }

        return Assemble(width, height, depth, type, interlace, rows.ToArray(), palette: null, alpha: null);
    }

    /// <summary>A row filtered as an encoder filters it, so that every filter of the format is read back.</summary>
    private static byte[] Filter(int filter, byte[] line, int step, byte[]? previousOf)
    {
        var filtered = new byte[line.Length];
        for (int i = 0; i < line.Length; i++)
        {
            int left = i >= step ? line[i - step] : 0;
            int up = previousOf is null ? 0 : previousOf[i];
            int corner = i >= step && previousOf is not null ? previousOf[i - step] : 0;
            int predictor = filter switch
            {
                0 => 0,
                1 => left,
                2 => up,
                3 => (left + up) / 2,
                _ => Paeth(left, up, corner),
            };
            filtered[i] = (byte)(line[i] - predictor);
        }

        return filtered;
    }

    private static int Paeth(int left, int up, int corner)
    {
        int estimate = left + up - corner;
        int toLeft = Math.Abs(estimate - left), toUp = Math.Abs(estimate - up), toCorner = Math.Abs(estimate - corner);
        return toLeft <= toUp && toLeft <= toCorner ? left : toUp <= toCorner ? up : corner;
    }

    private static byte[] PalettePng(int width, int height, byte[] palette, byte[] alpha, Func<int, int, int> index)
    {
        using var rows = new MemoryStream();
        for (int y = 0; y < height; y++)
        {
            rows.WriteByte(0);
            for (int x = 0; x < width; x++)
            {
                rows.WriteByte((byte)index(x, y));
            }
        }

        return Assemble(width, height, 8, 3, 0, rows.ToArray(), palette, alpha);
    }

    private static byte[] Assemble(int width, int height, int depth, int type, int interlace, byte[] rows, byte[]? palette, byte[]? alpha)
    {
        using var png = new MemoryStream();
        png.Write([0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A]);
        byte[] header = new byte[13];
        BinaryPrimitives.WriteInt32BigEndian(header, width);
        BinaryPrimitives.WriteInt32BigEndian(header.AsSpan(4), height);
        (header[8], header[9], header[12]) = ((byte)depth, (byte)type, (byte)interlace);
        Chunk(png, "IHDR", header);
        if (palette is not null)
        {
            Chunk(png, "PLTE", palette);
        }

        if (alpha is not null)
        {
            Chunk(png, "tRNS", alpha);
        }

        using var compressed = new MemoryStream();
        using (var deflate = new ZLibStream(compressed, CompressionLevel.Optimal, leaveOpen: true))
        {
            deflate.Write(rows);
        }

        Chunk(png, "IDAT", compressed.ToArray());
        Chunk(png, "IEND", []);
        return png.ToArray();
    }

    private static void Chunk(MemoryStream png, string type, byte[] data)
    {
        byte[] length = new byte[4];
        BinaryPrimitives.WriteInt32BigEndian(length, data.Length);
        png.Write(length);
        byte[] typed = [.. Encoding.ASCII.GetBytes(type), .. data];
        png.Write(typed);
        byte[] crc = new byte[4];
        BinaryPrimitives.WriteUInt32BigEndian(crc, Crc(typed));
        png.Write(crc);
    }

    private static uint Crc(byte[] data)
    {
        uint crc = 0xFFFFFFFF;
        foreach (byte value in data)
        {
            crc ^= value;
            for (int k = 0; k < 8; k++)
            {
                crc = (crc & 1) != 0 ? 0xEDB88320 ^ (crc >> 1) : crc >> 1;
            }
        }

        return crc ^ 0xFFFFFFFF;
    }

    /// <summary>An ICO of the given images, each (side, bits per pixel, bytes).</summary>
    private static byte[] Ico(params (int Side, int Bits, byte[] Data)[] images)
    {
        using var ico = new MemoryStream();
        byte[] head = [0, 0, 1, 0, (byte)images.Length, 0];
        ico.Write(head);
        int offset = 6 + (16 * images.Length);
        foreach ((int side, int bits, byte[] data) in images)
        {
            byte[] entry = new byte[16];
            entry[0] = entry[1] = (byte)(side == 256 ? 0 : side);
            BinaryPrimitives.WriteUInt16LittleEndian(entry.AsSpan(4), 1);
            BinaryPrimitives.WriteUInt16LittleEndian(entry.AsSpan(6), (ushort)bits);
            BinaryPrimitives.WriteUInt32LittleEndian(entry.AsSpan(8), (uint)data.Length);
            BinaryPrimitives.WriteUInt32LittleEndian(entry.AsSpan(12), (uint)offset);
            ico.Write(entry);
            offset += data.Length;
        }

        foreach ((_, _, byte[] data) in images)
        {
            ico.Write(data);
        }

        return ico.ToArray();
    }

    private static byte[] DibHeader(int side, int bits, int colours)
    {
        byte[] header = new byte[40];
        BinaryPrimitives.WriteInt32LittleEndian(header, 40);
        BinaryPrimitives.WriteInt32LittleEndian(header.AsSpan(4), side);
        BinaryPrimitives.WriteInt32LittleEndian(header.AsSpan(8), side * 2);
        BinaryPrimitives.WriteUInt16LittleEndian(header.AsSpan(12), 1);
        BinaryPrimitives.WriteUInt16LittleEndian(header.AsSpan(14), (ushort)bits);
        BinaryPrimitives.WriteInt32LittleEndian(header.AsSpan(32), colours);
        return header;
    }

    private static byte[] Bitmap32(int side, Func<int, int, (int R, int G, int B, int A)> colour)
    {
        using var bitmap = new MemoryStream();
        bitmap.Write(DibHeader(side, 32, 0));
        for (int row = side - 1; row >= 0; row--)
        {
            for (int x = 0; x < side; x++)
            {
                (int r, int g, int b, int a) = colour(x, row);
                bitmap.Write([(byte)b, (byte)g, (byte)r, (byte)a]);
            }
        }

        bitmap.Write(new byte[(side + 31) / 32 * 4 * side]);
        return bitmap.ToArray();
    }

    /// <summary>A 4-bit bitmap whose palette holds black, red and blue, with a mask.</summary>
    private static byte[] Bitmap4(int side, Func<int, int, int> index, Func<int, int, bool> masked)
    {
        using var bitmap = new MemoryStream();
        bitmap.Write(DibHeader(side, 4, 16));
        byte[] palette = new byte[64];
        (palette[6], palette[8]) = (255, 255);
        bitmap.Write(palette);
        int stride = ((side * 4) + 31) / 32 * 4;
        for (int row = side - 1; row >= 0; row--)
        {
            byte[] line = new byte[stride];
            for (int x = 0; x < side; x++)
            {
                line[x / 2] |= (byte)(index(x, row) << (x % 2 == 0 ? 4 : 0));
            }

            bitmap.Write(line);
        }

        int maskStride = (side + 31) / 32 * 4;
        for (int row = side - 1; row >= 0; row--)
        {
            byte[] line = new byte[maskStride];
            for (int x = 0; x < side; x++)
            {
                if (masked(x, row))
                {
                    line[x / 8] |= (byte)(0x80 >> (x % 8));
                }
            }

            bitmap.Write(line);
        }

        return bitmap.ToArray();
    }
}
