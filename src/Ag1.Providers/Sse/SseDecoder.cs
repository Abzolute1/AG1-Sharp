using System.Buffers;
using System.Globalization;
using System.IO.Pipelines;
using System.Runtime.CompilerServices;
using System.Text;

namespace Ag1.Providers.Sse;

/// <summary>
/// The server-sent events decoder (design spec P5.4 contract 4; plan revision 61, design notes C4),
/// read incrementally from a <see cref="PipeReader"/> as the event-stream format states it:
/// <list type="bullet">
/// <item><description>lines end in LF, CRLF or CR, a CR split from its LF across two reads included; a leading BOM is skipped;</description></item>
/// <item><description>a line starting <c>:</c> is a comment; a field without a colon has an empty value; one space after the colon is dropped;</description></item>
/// <item><description><c>data</c> lines are joined with LF, <c>event</c> defaults to <c>message</c>, <c>id</c> is kept unless it holds NUL and
/// stays until another replaces it, <c>retry</c> is kept when it is all digits; other fields are ignored;</description></item>
/// <item><description>a blank line dispatches the event, and an event without data is not dispatched;</description></item>
/// <item><description>an event of more than 2 MiB, or a line of more, raises <see cref="SseProtocolException"/> and reading stops.</description></item>
/// </list>
/// When the stream ends, <see cref="End"/> says whether an event was left without its blank line (<see cref="SseEnd.Truncated"/>):
/// such an event is never dispatched. Whether the stream carried its protocol's terminal event is for the adapter to judge.
/// </summary>
public sealed class SseDecoder
{
    /// <summary>The largest event, and the largest line, in bytes.</summary>
    public const int MaxEventBytes = 2 * 1024 * 1024;

    // A completed image includes the base64 data in a single JSON event. Other streams
    // keep their original 2 MiB cap. Bound the envelope as well as the decoded picture.
    private const int ImageEventBytes = 12 * 1024 * 1024;
    private readonly int _limit;

    /// <summary>Opens a decoder with the normal per-event bound.</summary>
    public SseDecoder() : this(images: false)
    {
    }

    internal SseDecoder(bool images)
    {
        _limit = images ? ImageEventBytes : MaxEventBytes;
    }

    private static readonly byte[] Bom = [0xEF, 0xBB, 0xBF];

    private readonly StringBuilder _data = new();
    private bool _hasData;
    private string? _event;
    private string? _id;
    private int? _retry;
    private long _eventBytes;
    private bool _pending;

    /// <summary>How the stream ended; meaningful once reading has finished without an exception.</summary>
    public SseEnd End { get; private set; } = SseEnd.Truncated;

    /// <summary>How many lines of fields no event takes were seen: unknown fields, ignored ids and retries. For diagnostics.</summary>
    public int Ignored { get; private set; }

    /// <summary>Reads events from <paramref name="reader"/> until it completes.</summary>
    /// <exception cref="SseProtocolException">An event or a line of more than the configured event bound.</exception>
    public async IAsyncEnumerable<SseEvent> ReadAsync(PipeReader reader, [EnumeratorCancellation] CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(reader);
        bool started = false;
        while (true)
        {
            ReadResult read = await reader.ReadAsync(cancellationToken).ConfigureAwait(false);
            ReadOnlySequence<byte> buffer = read.Buffer;
            if (!started)
            {
                if (buffer.Length < Bom.Length && !read.IsCompleted)
                {
                    reader.AdvanceTo(buffer.Start, buffer.End);
                    continue;
                }

                started = true;
                if (StartsWithBom(buffer))
                {
                    buffer = buffer.Slice(Bom.Length);
                }
            }

            var events = new List<SseEvent>();
            SequencePosition consumed = Lines(ref buffer, read.IsCompleted, events);
            reader.AdvanceTo(consumed, read.Buffer.End);
            foreach (SseEvent dispatched in events)
            {
                yield return dispatched;
            }

            if (read.IsCompleted)
            {
                // What is left was never closed by a blank line: a partial line, or fields without their dispatch.
                End = buffer.IsEmpty && !_pending ? SseEnd.Complete : SseEnd.Truncated;
                yield break;
            }
        }
    }

    private static bool StartsWithBom(ReadOnlySequence<byte> buffer)
    {
        if (buffer.Length < Bom.Length)
        {
            return false;
        }

        Span<byte> first = stackalloc byte[3];
        buffer.Slice(0, 3).CopyTo(first);
        return first.SequenceEqual(Bom);
    }

    /// <summary>Takes every whole line of <paramref name="buffer"/>, leaving the rest in it; returns where the taken part ends.</summary>
    private SequencePosition Lines(ref ReadOnlySequence<byte> buffer, bool completed, List<SseEvent> events)
    {
        var reader = new SequenceReader<byte>(buffer);
        while (!reader.End)
        {
            SequenceReader<byte> start = reader;
            if (!reader.TryReadToAny(out ReadOnlySequence<byte> line, "\r\n"u8, advancePastDelimiter: false))
            {
                if (reader.Remaining > _limit)
                {
                    throw new SseProtocolException(string.Create(CultureInfo.InvariantCulture, $"A line of more than {_limit} bytes."));
                }

                break;
            }

            reader.TryRead(out byte terminator);
            long length = line.Length + 1;
            if (terminator == '\r')
            {
                if (reader.End && !completed)
                {
                    // The LF of a CRLF may come in the next read: wait for it.
                    reader = start;
                    break;
                }

                if (reader.IsNext((byte)'\n', advancePast: true))
                {
                    length++;
                }
            }

            Line(line, length, events);
        }

        buffer = reader.UnreadSequence;
        return reader.Position;
    }

    private void Line(ReadOnlySequence<byte> bytes, long length, List<SseEvent> events)
    {
        if (bytes.IsEmpty)
        {
            Dispatch(events);
            return;
        }

        _eventBytes += length;
        if (_eventBytes > _limit)
        {
            throw new SseProtocolException(string.Create(CultureInfo.InvariantCulture, $"An event of more than {_limit} bytes."));
        }

        string line = Encoding.UTF8.GetString(bytes);
        if (line[0] == ':')
        {
            // A comment is no field: a stream that ends on one leaves no event without its end.
            return;
        }

        _pending = true;

        int colon = line.IndexOf(':', StringComparison.Ordinal);
        string field = colon < 0 ? line : line[..colon];
        string value = colon < 0 ? string.Empty : line[(colon + 1)..];
        if (value.StartsWith(' '))
        {
            value = value[1..];
        }

        switch (field)
        {
            case "event":
                _event = value;
                break;
            case "data":
                if (_hasData)
                {
                    _data.Append('\n');
                }

                _data.Append(value);
                _hasData = true;
                break;
            case "id" when !value.Contains('\0', StringComparison.Ordinal):
                _id = value;
                break;
            case "retry" when value.Length > 0 && value.All(char.IsAsciiDigit) && int.TryParse(value, NumberStyles.None, CultureInfo.InvariantCulture, out int retry):
                _retry = retry;
                break;
            default:
                Ignored++;
                break;
        }
    }

    private void Dispatch(List<SseEvent> events)
    {
        if (_hasData)
        {
            events.Add(new SseEvent(_event ?? "message", _data.ToString(), _id, _retry));
        }

        _data.Clear();
        _hasData = false;
        _event = null;
        _retry = null;
        _eventBytes = 0;
        _pending = false;
    }
}
