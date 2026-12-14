using System.Buffers;
using System.Globalization;
using System.Text;

namespace Ag1.Host.GitHub.Git;

/// <summary>
/// git's packet lines (gitprotocol-common, "pkt-line Format"): four hex digits giving the length of the line with them, then its bytes;
/// <c>0000</c> is a flush. A line carries at most 65,516 bytes. With side-band-64k each line's first byte names its band: 1 the data,
/// 2 progress and messages, 3 a fatal error.
/// </summary>
internal static class GitPackets
{
    /// <summary>The most bytes one line carries.</summary>
    public const int MaxData = 65516;

    /// <summary>A flush.</summary>
    public static ReadOnlySpan<byte> Flush => "0000"u8;

    /// <summary>Writes one line holding <paramref name="text"/>.</summary>
    public static void Write(IBufferWriter<byte> into, string text) => Write(into, Encoding.UTF8.GetBytes(text));

    /// <summary>Writes one line holding <paramref name="data"/>.</summary>
    /// <exception cref="ArgumentException">The data is longer than a line carries.</exception>
    public static void Write(IBufferWriter<byte> into, ReadOnlySpan<byte> data)
    {
        ArgumentNullException.ThrowIfNull(into);
        if (data.Length > MaxData)
        {
            throw new ArgumentException("A packet line carries at most 65516 bytes.", nameof(data));
        }

        into.Write(Encoding.ASCII.GetBytes((data.Length + 4).ToString("x4", CultureInfo.InvariantCulture)));
        into.Write(data);
    }

    /// <summary>Writes a flush.</summary>
    public static void WriteFlush(IBufferWriter<byte> into)
    {
        ArgumentNullException.ThrowIfNull(into);
        into.Write(Flush);
    }

    /// <summary>
    /// Reads the next line from <paramref name="stream"/>: its bytes, an empty array for a flush (or a delimiter), or null at the end of the
    /// stream. A length that is not four hex digits, or that the stream does not hold, is no packet line.
    /// </summary>
    /// <exception cref="InvalidDataException">The stream does not hold packet lines.</exception>
    public static async Task<byte[]?> ReadAsync(Stream stream, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(stream);
        byte[] head = new byte[4];
        int got = await FillAsync(stream, head, cancellationToken).ConfigureAwait(false);
        if (got == 0)
        {
            return null;
        }

        if (got < 4 || !int.TryParse(Encoding.ASCII.GetString(head), NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture, out int length))
        {
            throw new InvalidDataException("GitHub's answer is not in git's packet lines.");
        }

        if (length is 0 or 1 or 2)
        {
            return [];
        }

        if (length < 4 || length - 4 > MaxData)
        {
            throw new InvalidDataException("GitHub's answer holds a packet line of an impossible length.");
        }

        byte[] data = new byte[length - 4];
        if (await FillAsync(stream, data, cancellationToken).ConfigureAwait(false) != data.Length)
        {
            throw new InvalidDataException("GitHub's answer ended inside a packet line.");
        }

        return data;
    }

    /// <summary>A line's text without its line feed.</summary>
    public static string Text(ReadOnlySpan<byte> line)
    {
        string text = Encoding.UTF8.GetString(line);
        return text.EndsWith('\n') ? text[..^1] : text;
    }

    private static async Task<int> FillAsync(Stream stream, byte[] buffer, CancellationToken cancellationToken)
    {
        int total = 0;
        while (total < buffer.Length)
        {
            int read = await stream.ReadAsync(buffer.AsMemory(total), cancellationToken).ConfigureAwait(false);
            if (read == 0)
            {
                break;
            }

            total += read;
        }

        return total;
    }
}
