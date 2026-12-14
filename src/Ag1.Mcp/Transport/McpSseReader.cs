using System.Buffers;
using System.Text;
using Ag1.Domain.Errors;
using Ag1.Mcp.Wire;

namespace Ag1.Mcp.Transport;

/// <summary>
/// The events of an MCP server's <c>text/event-stream</c> answer (P7.4 contract 2; plan revision 108, design notes
/// C7): each event's <c>data</c> lines joined with <c>\n</c> are one message; comments, other fields and events named anything
/// but <c>message</c> are ignored, and so is an event whose data is empty, as a server's priming event is. The last event id and
/// the last <c>retry</c> are kept, so that a stream cut off can be resumed (audit 2026-12-02 T13). A line is at most 1 MiB and
/// eight bytes, a message at most 1 MiB, the whole stream at most 8 MiB.
/// </summary>
internal sealed class McpSseReader
{
    private const int ChunkBytes = 16 * 1024;
    // A message of 1 MiB, with room for "data: " and a carriage return before the line's end.
    private const int MaxLineBytes = McpLimits.MaxMessageBytes + 8;
    private const int MaxIdBytes = 1024;

    private readonly Stream _stream;
    private readonly byte[] _chunk = new byte[ChunkBytes];
    private int _start;
    private int _end;
    private long _read;

    /// <summary>Reads the events of <paramref name="stream"/>, which the caller owns.</summary>
    public McpSseReader(Stream stream) => _stream = stream;

    /// <summary>The id of the last event that named one, or null.</summary>
    public string? LastEventId { get; private set; }

    /// <summary>The last <c>retry</c> the stream gave, in milliseconds, or null.</summary>
    public int? RetryMs { get; private set; }

    /// <summary>Every message of the stream, in order, read to its end.</summary>
    /// <exception cref="McpException">A line, a message or the stream is too large.</exception>
    public async Task<IReadOnlyList<byte[]>> ReadAllAsync(CancellationToken cancellationToken)
    {
        var messages = new List<byte[]>();
        var data = new ArrayBufferWriter<byte>();
        bool hasData = false;
        bool named = false;
        while (await ReadLineAsync(cancellationToken).ConfigureAwait(false) is { } line)
        {
            if (line.Length == 0)
            {
                Dispatch(messages, data, hasData && !named);
                data = new ArrayBufferWriter<byte>();
                hasData = false;
                named = false;
                continue;
            }

            if (line[0] == (byte)':')
            {
                continue;
            }

            (string field, ReadOnlyMemory<byte> value) = Field(line);
            if (string.Equals(field, "data", StringComparison.Ordinal))
            {
                if (hasData)
                {
                    data.Write("\n"u8);
                }

                if (data.WrittenCount + value.Length > McpLimits.MaxMessageBytes)
                {
                    throw new McpException(ErrorCodes.McpMessageTooLarge, "An event of the MCP server's stream is larger than 1 MiB.");
                }

                data.Write(value.Span);
                hasData = true;
            }
            else if (string.Equals(field, "event", StringComparison.Ordinal))
            {
                named = !value.Span.SequenceEqual("message"u8);
            }
            else if (string.Equals(field, "id", StringComparison.Ordinal) && value.Length <= MaxIdBytes && !value.Span.Contains((byte)0))
            {
                LastEventId = Encoding.UTF8.GetString(value.Span);
            }
            else if (string.Equals(field, "retry", StringComparison.Ordinal) && int.TryParse(value.Span, System.Globalization.NumberStyles.None, System.Globalization.CultureInfo.InvariantCulture, out int retry))
            {
                RetryMs = retry;
            }
        }

        Dispatch(messages, data, hasData && !named);
        return messages;
    }

    private static void Dispatch(List<byte[]> messages, ArrayBufferWriter<byte> data, bool take)
    {
        if (take && data.WrittenCount > 0)
        {
            messages.Add(data.WrittenSpan.ToArray());
        }
    }

    private static (string Field, ReadOnlyMemory<byte> Value) Field(byte[] line)
    {
        int colon = Array.IndexOf(line, (byte)':');
        if (colon < 0)
        {
            return (Encoding.UTF8.GetString(line), ReadOnlyMemory<byte>.Empty);
        }

        int start = colon + 1 < line.Length && line[colon + 1] == (byte)' ' ? colon + 2 : colon + 1;
        return (Encoding.UTF8.GetString(line, 0, colon), line.AsMemory(start));
    }

    private async Task<byte[]?> ReadLineAsync(CancellationToken cancellationToken)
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
                    return line.WrittenCount == 0 ? null : Trim(line);
                }

                _read += _end;
                if (_read > McpLimits.MaxOperationBytes)
                {
                    throw new McpException(ErrorCodes.McpOperationTooLarge, "The MCP server's stream is larger than 8 MiB.");
                }
            }

            int newline = Array.IndexOf(_chunk, (byte)'\n', _start, _end - _start);
            int take = (newline < 0 ? _end : newline) - _start;
            if (line.WrittenCount + take > MaxLineBytes)
            {
                throw new McpException(ErrorCodes.McpMessageTooLarge, "A line of the MCP server's stream is larger than 1 MiB.");
            }

            line.Write(_chunk.AsSpan(_start, take));
            _start += take;
            if (newline >= 0)
            {
                _start++;
                return Trim(line);
            }
        }
    }

    private static byte[] Trim(ArrayBufferWriter<byte> line)
    {
        ReadOnlySpan<byte> bytes = line.WrittenSpan;
        return (bytes.Length > 0 && bytes[^1] == (byte)'\r' ? bytes[..^1] : bytes).ToArray();
    }
}
