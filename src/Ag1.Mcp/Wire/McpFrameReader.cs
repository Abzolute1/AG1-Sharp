using System.Buffers;
using Ag1.Domain.Errors;

namespace Ag1.Mcp.Wire;

/// <summary>
/// Reads the messages a stdio server writes, one per line (P7.4 contracts 1 and 2; plan revision 104,
/// design notes C3). A <c>\r</c> just before the <c>\n</c> is dropped. A line longer than 1 MiB is refused without
/// holding more than 1 MiB and one byte of it; an empty line, or a stream that ends inside a line, is malformed.
/// </summary>
public sealed class McpFrameReader
{
    private const int ChunkBytes = 64 * 1024;

    // The line so far: at most a message and the carriage return that may end it.
    private const int MaxHeldBytes = McpLimits.MaxMessageBytes + 1;

    private readonly Stream _stream;
    private readonly byte[] _chunk = new byte[ChunkBytes];
    private int _start;
    private int _end;

    /// <summary>Reads lines from <paramref name="stream"/>, which the caller owns.</summary>
    public McpFrameReader(Stream stream)
    {
        ArgumentNullException.ThrowIfNull(stream);
        _stream = stream;
    }

    /// <summary>The next message's bytes, without its line's end; null when the stream ends between messages.</summary>
    /// <exception cref="McpException">The line is too long, empty, or cut off by the end of the stream.</exception>
    public async ValueTask<byte[]?> ReadAsync(CancellationToken cancellationToken)
    {
        var line = new ArrayBufferWriter<byte>();
        while (true)
        {
            if (_start == _end)
            {
                _start = 0;
                _end = await _stream.ReadAsync(_chunk.AsMemory(), cancellationToken).ConfigureAwait(false);
                if (_end == 0)
                {
                    return line.WrittenCount == 0 ? null : throw new McpException(ErrorCodes.McpMalformed, "The MCP server's output ended inside a message.");
                }
            }

            int newline = Array.IndexOf(_chunk, (byte)'\n', _start, _end - _start);
            int take = (newline < 0 ? _end : newline) - _start;
            if (line.WrittenCount + take > MaxHeldBytes)
            {
                throw TooLarge();
            }

            line.Write(_chunk.AsSpan(_start, take));
            _start += take;
            if (newline >= 0)
            {
                _start++;
                return Finish(line);
            }
        }
    }

    private static byte[] Finish(ArrayBufferWriter<byte> line)
    {
        ReadOnlySpan<byte> bytes = line.WrittenSpan;
        int length = bytes.Length > 0 && bytes[^1] == (byte)'\r' ? bytes.Length - 1 : bytes.Length;
        if (length > McpLimits.MaxMessageBytes)
        {
            throw TooLarge();
        }

        return length == 0 ? throw new McpException(ErrorCodes.McpMalformed, "The MCP server wrote an empty line.") : bytes[..length].ToArray();
    }

    private static McpException TooLarge() => new(ErrorCodes.McpMessageTooLarge, "The MCP server wrote a message larger than 1 MiB.");
}
