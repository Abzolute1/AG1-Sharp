using System.Buffers.Binary;
using System.IO.Compression;
using System.Text;

namespace Ag1.Host.Tests.Mcp.Catalog.Support;

/// <summary>Images made for a test: a PNG of one colour, square or not.</summary>
internal static class TestImages
{
    /// <summary>A <paramref name="width"/> by <paramref name="height"/> RGBA PNG of one colour of <paramref name="alpha"/>.</summary>
    public static byte[] Png(int width = 16, int height = 16, byte alpha = 255)
    {
        using var rows = new MemoryStream();
        for (int y = 0; y < height; y++)
        {
            rows.WriteByte(0);
            for (int x = 0; x < width; x++)
            {
                rows.Write([10, 20, 30, alpha]);
            }
        }

        using var compressed = new MemoryStream();
        using (var deflate = new ZLibStream(compressed, CompressionLevel.Fastest, leaveOpen: true))
        {
            deflate.Write(rows.ToArray());
        }

        byte[] header = new byte[13];
        BinaryPrimitives.WriteInt32BigEndian(header, width);
        BinaryPrimitives.WriteInt32BigEndian(header.AsSpan(4), height);
        (header[8], header[9]) = (8, 6);
        using var png = new MemoryStream();
        png.Write([0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A]);
        foreach ((string type, byte[] data) in new[] { ("IHDR", header), ("IDAT", compressed.ToArray()), ("IEND", Array.Empty<byte>()) })
        {
            byte[] length = new byte[4];
            BinaryPrimitives.WriteInt32BigEndian(length, data.Length);
            png.Write(length);
            byte[] typed = [.. Encoding.ASCII.GetBytes(type), .. data];
            png.Write(typed);
            uint crc = 0xFFFFFFFF;
            foreach (byte value in typed)
            {
                crc ^= value;
                for (int k = 0; k < 8; k++)
                {
                    crc = (crc & 1) != 0 ? 0xEDB88320 ^ (crc >> 1) : crc >> 1;
                }
            }

            byte[] tail = new byte[4];
            BinaryPrimitives.WriteUInt32BigEndian(tail, crc ^ 0xFFFFFFFF);
            png.Write(tail);
        }

        return png.ToArray();
    }
}
