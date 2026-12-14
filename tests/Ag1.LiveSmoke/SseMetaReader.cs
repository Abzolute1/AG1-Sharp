using System.Buffers;
using System.Text;
using System.Text.Json;
using Ag1.Domain.Secrets;

namespace Ag1.LiveSmoke;

/// <summary>
/// Reads a Messages API response as it passes, for its metadata only, into an <see cref="Exchange"/>. A 200 is an event stream:
/// <c>event:</c> and <c>data:</c> lines, an empty line ending each event. It reads <c>message_start.message</c>'s <c>id</c>,
/// <c>model</c>, <c>usage</c> and <c>input_transformations</c>; each <c>content_block_start</c>'s block type and the first
/// <c>content_block_delta</c>'s time; <c>message_delta</c>'s <c>stop_reason</c>, <c>stop_details</c>, <c>usage</c> and
/// <c>input_transformations</c>; <c>message_stop</c>; and an <c>error</c> event. Any other event or member is kept as unrecognized.
/// Any other status has a JSON error body: <c>error.type</c>, <c>error.message</c> and <c>request_id</c>. Text, thinking and tool
/// input are never kept.
/// </summary>
internal sealed class SseMetaReader
{
    private const int MaxErrorBody = 64 * 1024;
    private const int MaxNote = 300;

    private static readonly HashSet<string> MessageMembers = new(StringComparer.Ordinal) { "id", "type", "role", "model", "content", "stop_reason", "stop_sequence", "stop_details", "usage", "input_transformations", "container" };
    private static readonly HashSet<string> DeltaMembers = new(StringComparer.Ordinal) { "stop_reason", "stop_sequence", "stop_details", "container" };
    private static readonly HashSet<string> UsageMembers = new(StringComparer.Ordinal) { "input_tokens", "output_tokens", "cache_creation_input_tokens", "cache_read_input_tokens", "cache_creation" };
    private static readonly HashSet<string> KnownBlocks = new(StringComparer.Ordinal) { "text", "thinking", "redacted_thinking", "tool_use" };
    private static readonly HashSet<string> KnownDeltas = new(StringComparer.Ordinal) { "text_delta", "thinking_delta", "signature_delta", "input_json_delta" };

    private readonly Exchange _exchange;
    private readonly Func<double> _elapsedMs;
    private readonly Action? _onFirstDelta;
    private readonly bool _stream;
    private readonly ArrayBufferWriter<byte> _line = new();
    private readonly StringBuilder _data = new();
    private string? _event;

    /// <summary>A reader into <paramref name="exchange"/>, whose times come from <paramref name="elapsedMs"/>.</summary>
    /// <param name="exchange">Where it writes.</param>
    /// <param name="stream">Whether the body is an event stream (a 200); otherwise it is an error body.</param>
    /// <param name="elapsedMs">Milliseconds since the request was sent.</param>
    /// <param name="onFirstDelta">Called once, when the first content delta arrives.</param>
    public SseMetaReader(Exchange exchange, bool stream, Func<double> elapsedMs, Action? onFirstDelta)
    {
        _exchange = exchange;
        _stream = stream;
        _elapsedMs = elapsedMs;
        _onFirstDelta = onFirstDelta;
    }

    /// <summary>Takes in the next bytes of the body.</summary>
    public void Feed(ReadOnlySpan<byte> bytes)
    {
        if (!_stream)
        {
            if (_line.WrittenCount + bytes.Length <= MaxErrorBody)
            {
                _line.Write(bytes);
            }

            return;
        }

        foreach (byte one in bytes)
        {
            if (one == (byte)'\n')
            {
                Line(_line.WrittenSpan);
                _line.Clear();
            }
            else
            {
                _line.Write([one]);
            }
        }
    }

    /// <summary>The body ended: an error body is read now.</summary>
    public void Finish()
    {
        if (!_stream && _line.WrittenCount > 0)
        {
            ReadErrorBody(_line.WrittenMemory);
            _line.Clear();
        }
    }

    /// <summary>The words a provider wrote, redacted and cut, as they may be kept.</summary>
    public static string Words(string? text) => Cut(Redactor.Shared.Redact(text ?? string.Empty), 512);

    private static string Cut(string text, int most) => text.Length <= most ? text : text[..most] + "...";

    private static long Count(JsonElement usage, string member) =>
        usage.TryGetProperty(member, out JsonElement value) && value.ValueKind == JsonValueKind.Number && value.TryGetInt64(out long count) ? count : 0;

    private static string? Text(JsonElement element, string member) =>
        element.ValueKind == JsonValueKind.Object && element.TryGetProperty(member, out JsonElement value) && value.ValueKind == JsonValueKind.String ? value.GetString() : null;

    private void Line(ReadOnlySpan<byte> raw)
    {
        string line = Encoding.UTF8.GetString(raw).TrimEnd('\r');
        if (line.Length == 0)
        {
            Dispatch();
            return;
        }

        if (line.StartsWith("event:", StringComparison.Ordinal))
        {
            _event = line[6..].TrimStart(' ');
        }
        else if (line.StartsWith("data:", StringComparison.Ordinal))
        {
            string data = line[5..];
            _data.Append(_data.Length > 0 ? "\n" : string.Empty).Append(data.StartsWith(' ') ? data[1..] : data);
        }
    }

    private void Dispatch()
    {
        string? name = _event;
        string data = _data.ToString();
        _event = null;
        _data.Clear();
        if (data.Length == 0)
        {
            return;
        }

        try
        {
            using JsonDocument document = JsonDocument.Parse(data);
            JsonElement root = document.RootElement;
            Event(Text(root, "type") ?? name ?? "?", root);
        }
        catch (JsonException)
        {
            _exchange.Unrecognized.Add("unparsable data of event " + (name ?? "?"));
        }
    }

    private void Event(string type, JsonElement root)
    {
        switch (type)
        {
            case "message_start" when root.TryGetProperty("message", out JsonElement message):
                _exchange.MessageId = Text(message, "id");
                _exchange.ResponseModel = Text(message, "model");
                Members("message", message, MessageMembers);
                if (message.TryGetProperty("usage", out JsonElement first))
                {
                    _exchange.UsageAtStart = Usage(first);
                    _exchange.Usage = _exchange.UsageAtStart;
                }

                Transformations(message);
                break;
            case "content_block_start":
                _exchange.FirstBlockMs ??= _elapsedMs();
                string block = root.TryGetProperty("content_block", out JsonElement content) ? Text(content, "type") ?? "?" : "?";
                _exchange.BlockTypes.Add(block);
                if (!KnownBlocks.Contains(block))
                {
                    _exchange.Unrecognized.Add("content_block " + Cut(content.GetRawText(), MaxNote));
                }

                break;
            case "content_block_delta":
                if (_exchange.FirstTokenMs is null)
                {
                    _exchange.FirstTokenMs = _elapsedMs();
                    _onFirstDelta?.Invoke();
                }

                if (root.TryGetProperty("delta", out JsonElement delta) && Text(delta, "type") is { } kind && !KnownDeltas.Contains(kind))
                {
                    _exchange.Unrecognized.Add("delta " + kind);
                }

                break;
            case "message_delta":
                MessageDelta(root);
                break;
            case "message_stop":
                _exchange.Completed = true;
                break;
            case "content_block_stop":
                break;
            case "ping":
                _exchange.Pings++;
                break;
            case "error":
                JsonElement error = root.TryGetProperty("error", out JsonElement inner) ? inner : default;
                _exchange.ErrorType = Text(error, "type");
                _exchange.ErrorMessage = Words(Text(error, "message"));
                _exchange.RequestId ??= Text(root, "request_id");
                break;
            default:
                _exchange.Unrecognized.Add("event " + type + " " + Cut(root.GetRawText(), MaxNote));
                break;
        }
    }

    private void MessageDelta(JsonElement root)
    {
        if (root.TryGetProperty("delta", out JsonElement delta))
        {
            _exchange.StopReason = Text(delta, "stop_reason") ?? _exchange.StopReason;
            if (delta.TryGetProperty("stop_details", out JsonElement details) && details.ValueKind != JsonValueKind.Null)
            {
                _exchange.StopDetails = Cut(details.GetRawText(), MaxNote);
            }

            Members("message_delta.delta", delta, DeltaMembers);
        }

        if (root.TryGetProperty("usage", out JsonElement usage))
        {
            UsageFigures later = Usage(usage);
            _exchange.Usage = _exchange.Usage is { } earlier ? earlier.Merge(later) : later;
        }

        Transformations(root);
        Members("message_delta", root, new HashSet<string>(StringComparer.Ordinal) { "type", "delta", "usage", "input_transformations" });
    }

    private UsageFigures Usage(JsonElement usage)
    {
        long? fiveMinutes = null, oneHour = null;
        if (usage.TryGetProperty("cache_creation", out JsonElement creation) && creation.ValueKind == JsonValueKind.Object)
        {
            fiveMinutes = Count(creation, "ephemeral_5m_input_tokens");
            oneHour = Count(creation, "ephemeral_1h_input_tokens");
        }

        // usage.output_tokens_details.thinking_tokens, as the first live run's responses carried it; cumulative like the rest.
        if (usage.TryGetProperty("output_tokens_details", out JsonElement details) && details.ValueKind == JsonValueKind.Object && details.TryGetProperty("thinking_tokens", out JsonElement thinking) && thinking.TryGetInt64(out long thought))
        {
            _exchange.ThinkingTokens = Math.Max(_exchange.ThinkingTokens ?? 0, thought);
        }

        foreach (JsonProperty other in usage.EnumerateObject().Where(static member => !UsageMembers.Contains(member.Name)))
        {
            string note = other.Name + "=" + Cut(other.Value.GetRawText(), MaxNote);
            if (!_exchange.UsageOther.Contains(note, StringComparer.Ordinal))
            {
                _exchange.UsageOther.Add(note);
            }
        }

        return new UsageFigures(Count(usage, "input_tokens"), Count(usage, "output_tokens"), Count(usage, "cache_creation_input_tokens"), Count(usage, "cache_read_input_tokens"), fiveMinutes, oneHour);
    }

    private void Transformations(JsonElement holder)
    {
        if (!holder.TryGetProperty("input_transformations", out JsonElement list))
        {
            return;
        }

        _exchange.TransformationsReported = true;
        if (list.ValueKind != JsonValueKind.Array)
        {
            return;
        }

        foreach (JsonElement entry in list.EnumerateArray())
        {
            var found = new Transformation(Text(entry, "type") ?? "?", Text(entry, "reason"), Text(entry, "path"));
            if (!_exchange.Transformations.Contains(found))
            {
                _exchange.Transformations.Add(found);
            }
        }
    }

    private void Members(string where, JsonElement element, HashSet<string> known)
    {
        if (element.ValueKind != JsonValueKind.Object)
        {
            return;
        }

        foreach (JsonProperty member in element.EnumerateObject().Where(member => !known.Contains(member.Name) && member.Value.ValueKind != JsonValueKind.Null))
        {
            _exchange.Unrecognized.Add(where + "." + member.Name + "=" + Cut(member.Value.GetRawText(), MaxNote));
        }
    }

    private void ReadErrorBody(ReadOnlyMemory<byte> body)
    {
        try
        {
            using JsonDocument document = JsonDocument.Parse(body);
            JsonElement root = document.RootElement;
            JsonElement error = root.ValueKind == JsonValueKind.Object && root.TryGetProperty("error", out JsonElement inner) ? inner : default;
            _exchange.ErrorType = Text(error, "type");
            _exchange.ErrorMessage = Words(Text(error, "message"));
            _exchange.RequestId ??= Text(root, "request_id");
        }
        catch (JsonException)
        {
            _exchange.ErrorMessage = Words(Encoding.UTF8.GetString(body.Span));
        }
    }
}
