namespace Ag1.Host.Images;

/// <summary>What kind of image a file's first bytes say it is, and bounded reads (images of 2026-12-04).</summary>
internal static class ImageBytes
{
    /// <summary>The media type the signature of <paramref name="bytes"/> names: PNG, JPEG, GIF, WebP or BMP; null for anything else.</summary>
    public static string? Sniff(ReadOnlySpan<byte> bytes) => Contracts.Model.ImageSignature.Of(bytes);

    /// <summary>The media type of an SVG drawing.</summary>
    public const string SvgType = "image/svg+xml";

    /// <summary>
    /// Whether <paramref name="bytes"/> are an SVG drawing (images out of 2026-12-05): UTF-8 text throughout, beginning, after a byte
    /// order mark and white space, with markup, whose root element within its first 4 KiB is <c>svg</c>. Whether it can be drawn is the
    /// desktop's cleaner's to say.
    /// </summary>
    public static bool IsSvg(ReadOnlySpan<byte> bytes)
    {
        ReadOnlySpan<byte> text = bytes.StartsWith((ReadOnlySpan<byte>)[0xEF, 0xBB, 0xBF]) ? bytes[3..] : bytes;
        text = text.TrimStart(" \t\r\n"u8);
        if (text.IsEmpty || text[0] != (byte)'<' || !System.Text.Unicode.Utf8.IsValid(bytes))
        {
            return false;
        }

        ReadOnlySpan<byte> head = text[..Math.Min(text.Length, 4096)];
        int at = head.IndexOf("<svg"u8);
        return at >= 0 && at + 4 < head.Length && head[at + 4] is (byte)' ' or (byte)'>' or (byte)'\t' or (byte)'\r' or (byte)'\n' or (byte)'/';
    }

    /// <summary>The whole of <paramref name="stream"/> when it is at most <paramref name="max"/> bytes; null when it is longer.</summary>
    public static async Task<byte[]?> ReadAtMostAsync(Stream stream, long max, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(stream);
        using var buffer = new MemoryStream();
        byte[] chunk = new byte[81_920];
        int read;
        while ((read = await stream.ReadAsync(chunk, cancellationToken).ConfigureAwait(false)) > 0)
        {
            if (buffer.Length + read > max)
            {
                return null;
            }

            await buffer.WriteAsync(chunk.AsMemory(0, read), cancellationToken).ConfigureAwait(false);
        }

        return buffer.ToArray();
    }
}
