using System.Text.Json;
using Ag1.Contracts.Model;
using Ag1.Domain.Errors;
using Ag1.Providers.Sse;

namespace Ag1.Providers.Anthropic;

/// <summary>
/// Maps the SSE events of one Anthropic response to neutral events (design spec P5.4 contract 5's table; plan
/// revision 62, design notes C4). It yields at most one <see cref="Error"/>, and after an
/// error or <c>message_stop</c> it is <see cref="Ended"/>: nothing more is read.
/// </summary>
internal sealed class AnthropicEvents : IEventMapper
{
    private int _next;
    private Block? _open;
    private bool _started;
    private bool _called;
    private StopReason? _reason;
    private long _input;
    private long _output;
    private long _cached;
    private long _written;
    private long _writtenLong;

    private enum Kind
    {
        Text,
        Thinking,
        Tool,
        Opaque,
    }

    /// <summary>Whether the response is over: it stopped or failed.</summary>
    public bool Ended { get; private set; }

    /// <summary>Whether it ended with <c>message_stop</c>.</summary>
    public bool Stopped { get; private set; }

    /// <summary>Events and deltas of kinds this adapter does not know, ignored (forward compatibility) and counted.</summary>
    public int Ignored { get; private set; }

    /// <summary>Whether content has begun: a <c>content_block_start</c> arrived, which ends the prefill wait.</summary>
    public bool Began { get; private set; }

    /// <summary>The neutral events for <paramref name="sse"/>, added to <paramref name="output"/>.</summary>
    public void Map(SseEvent sse, List<ModelEvent> output)
    {
        if (Ended)
        {
            return;
        }

        Began |= string.Equals(sse.Event, "content_block_start", StringComparison.Ordinal);
        try
        {
            using JsonDocument document = JsonDocument.Parse(sse.Data);
            JsonElement data = document.RootElement;
            string name = string.Equals(sse.Event, "message", StringComparison.Ordinal) ? Text(data, "type") : sse.Event;
            Require(string.Equals(Text(data, "type"), name, StringComparison.Ordinal), "an event whose type is not its name");
            Dispatch(name, data, output);
        }
        catch (Exception malformed) when (malformed is JsonException or InvalidOperationException or KeyNotFoundException or FormatException or OverflowException)
        {
            Fail(output, ErrorCodes.ProviderResponseMalformed);
        }
    }

    /// <summary>The stream ended: without <c>message_stop</c> that is a truncated response (AC-5.04).</summary>
    public void End(List<ModelEvent> output)
    {
        if (!Ended)
        {
            Fail(output, ErrorCodes.ProviderStreamTruncated);
        }
    }

    /// <summary>The response failed with <paramref name="code"/>: one error, and nothing after it.</summary>
    public void Fail(List<ModelEvent> output, ErrorCode code, int? retryAfterMs = null, string? words = null, string? requestId = null)
    {
        if (!Ended)
        {
            output.Add(new Error(code.Class, code.Value, retryAfterMs, words, requestId));
            Ended = true;
        }
    }

    private static string Text(JsonElement element, string member) =>
        element.GetProperty(member) is { ValueKind: JsonValueKind.String } text ? text.GetString()! : throw new FormatException(member);

    private static long Count(JsonElement usage, string member) =>
        usage.TryGetProperty(member, out JsonElement count) && count.ValueKind != JsonValueKind.Null ? count.GetInt64() : 0;

    private static void Require(bool condition, string problem)
    {
        if (!condition)
        {
            throw new FormatException(problem);
        }
    }

    /// <summary>
    /// The neutral reason for an Anthropic one. A reason this adapter does not know never discards a complete answer (audit
    /// 2026-12-02, P8): it is counted as ignored and read from the answer itself, a tool call's when the answer made one and
    /// the end of the turn otherwise. A full context window is the length limit by another name.
    /// </summary>
    private StopReason Reason(string reason)
    {
        switch (reason)
        {
            case "end_turn" or "stop_sequence":
                return StopReason.EndTurn;
            case "tool_use":
                return StopReason.ToolUse;
            case "max_tokens" or "model_context_window_exceeded":
                return StopReason.MaxTokens;
            case "refusal":
                return StopReason.Refusal;
            case "pause_turn":
                return StopReason.PauseTurn;
            default:
                Ignored++;
                return _called ? StopReason.ToolUse : StopReason.EndTurn;
        }
    }

    private void Dispatch(string name, JsonElement data, List<ModelEvent> output)
    {
        switch (name)
        {
            case "message_start":
                Require(!_started, "a second message_start");
                _started = true;
                Account(data.GetProperty("message").GetProperty("usage"), output, start: true);
                break;
            case "content_block_start":
                Require(_started && _open is null, "a block starts while another is open");
                int index = data.GetProperty("index").GetInt32();
                Require(index == _next, "a block out of order");
                Start(index, data.GetProperty("content_block"), output);
                break;
            case "content_block_delta":
                Require(_open is not null && data.GetProperty("index").GetInt32() == _open.Index, "a delta for a block that is not open");
                Delta(data.GetProperty("delta"), output);
                break;
            case "content_block_stop":
                Require(_open is not null && data.GetProperty("index").GetInt32() == _open.Index, "a block ends that is not open");
                Close(output);
                break;
            case "message_delta":
                Require(_started && _open is null, "the message ends while a block is open");
                if (data.GetProperty("delta").TryGetProperty("stop_reason", out JsonElement reason) && reason.ValueKind == JsonValueKind.String)
                {
                    _reason = Reason(reason.GetString()!);
                }

                if (data.TryGetProperty("usage", out JsonElement usage))
                {
                    Account(usage, output, start: false);
                }

                break;
            case "message_stop":
                Require(_reason is not null && _open is null, "the message stops without a stop reason");
                output.Add(new Stop(_reason!.Value));
                Ended = true;
                Stopped = true;
                break;
            case "ping":
                break;
            case "error":
                string? type = ProviderErrors.TypeOf(data);
                (string? words, string? requestId) = ProviderFailure.Describe(data);
                Fail(output, ProviderErrors.Classify(status: null, type), words: words, requestId: requestId);
                break;
            default:
                Ignored++;
                break;
        }
    }

    /// <summary>
    /// Usage as cumulative figures: what they add since the last ones is emitted; a figure that falls is malformed. The input is every
    /// input token: <c>input_tokens</c> (neither read from nor written to the cache), <c>cache_creation_input_tokens</c> (written) and
    /// <c>cache_read_input_tokens</c> (read), as the API documents them; of the written ones, <c>cache_creation.ephemeral_1h_input_tokens</c>
    /// were written for an hour (cost meter of 2026-12-03). Thinking is billed, and counted, as output.
    /// </summary>
    private void Account(JsonElement usage, List<ModelEvent> output, bool start)
    {
        long cached = Count(usage, "cache_read_input_tokens");
        long written = Count(usage, "cache_creation_input_tokens");
        long writtenLong = usage.TryGetProperty("cache_creation", out JsonElement creation) && creation.ValueKind == JsonValueKind.Object ? Count(creation, "ephemeral_1h_input_tokens") : 0;
        bool hasInput = usage.TryGetProperty("input_tokens", out _);
        Require(hasInput || !start, "message_start without input tokens");
        long input = hasInput ? Count(usage, "input_tokens") + written + cached : _input;
        cached = hasInput ? cached : _cached;
        written = hasInput ? written : _written;
        writtenLong = hasInput ? Math.Min(writtenLong, written) : _writtenLong;
        long produced = usage.TryGetProperty("output_tokens", out _) ? Count(usage, "output_tokens") : _output;
        Require(input >= _input && produced >= _output && cached >= _cached && written >= _written && writtenLong >= _writtenLong, "a usage figure falls");
        if (start || input != _input || produced != _output || cached != _cached || written != _written || writtenLong != _writtenLong)
        {
            output.Add(new Usage(
                checked((int)(input - _input)),
                checked((int)(produced - _output)),
                checked((int)(cached - _cached)),
                checked((int)(written - _written)),
                checked((int)(writtenLong - _writtenLong))));
        }

        (_input, _output, _cached, _written, _writtenLong) = (input, produced, cached, written, writtenLong);
    }

    private void Start(int index, JsonElement block, List<ModelEvent> output)
    {
        string type = Text(block, "type");
        switch (type)
        {
            case "text":
                _open = new Block(index, Kind.Text);
                Emit(output, block.TryGetProperty("text", out JsonElement text) ? text.GetString() : null, static said => new TextDelta(said));
                break;
            case "thinking":
                _open = new Block(index, Kind.Thinking)
                {
                    Signature = block.TryGetProperty("signature", out JsonElement signature) && signature.GetString() is { Length: > 0 } signed ? signed : null,
                };
                Emit(output, block.TryGetProperty("thinking", out JsonElement thought) ? thought.GetString() : null, static thinking => new ThinkingDelta(thinking));
                break;
            case "tool_use":
                _open = new Block(index, Kind.Tool)
                {
                    Id = Text(block, "id"),
                    Input = block.TryGetProperty("input", out JsonElement input) ? input.GetRawText() : null,
                };
                output.Add(new ToolCallStart(_open.Id, Text(block, "name")));
                _called = true;
                break;
            default:
                _open = new Block(index, Kind.Opaque) { Input = block.GetRawText(), Boundary = string.Equals(type, "fallback", StringComparison.Ordinal) };

                // A switch of model voids the calls before it, so only the calls after it can make an unknown reason a call's.
                _called &= !_open.Boundary;
                break;
        }

        _next++;
    }

    private void Delta(JsonElement delta, List<ModelEvent> output)
    {
        Block open = _open!;
        if (open.Kind == Kind.Opaque)
        {
            Ignored++;
            return;
        }

        switch (Text(delta, "type"))
        {
            case "text_delta":
                Require(open.Kind == Kind.Text, "text for a block that is not text");
                Emit(output, Text(delta, "text"), static said => new TextDelta(said));
                break;
            case "thinking_delta":
                Require(open.Kind == Kind.Thinking, "thinking for a block that is not thinking");
                Emit(output, Text(delta, "thinking"), static thinking => new ThinkingDelta(thinking));
                break;
            case "signature_delta":
                Require(open.Kind == Kind.Thinking, "a signature for a block that is not thinking");
                output.Add(new ThinkingSignature(Text(delta, "signature")));
                open.Signature = null;
                break;
            case "input_json_delta":
                Require(open.Kind == Kind.Tool, "tool input for a block that is not a tool call");
                open.Deltas = true;
                Emit(output, Text(delta, "partial_json"), json => new ToolCallArgsDelta(open.Id, json));
                break;
            default:
                Ignored++;
                break;
        }
    }

    private void Close(List<ModelEvent> output)
    {
        Block open = _open!;
        switch (open.Kind)
        {
            case Kind.Tool:
                // The input of a call that streamed none is the one its start held, unless that is the empty object.
                if (!open.Deltas && open.Input is { } input && !IsEmptyObject(input))
                {
                    output.Add(new ToolCallArgsDelta(open.Id, input));
                }

                output.Add(new ToolCallEnd(open.Id));
                break;
            case Kind.Opaque:
                output.Add(new OpaqueContent(open.Input!, open.Boundary));
                break;
            case Kind.Thinking when open.Signature is { } signature:
                output.Add(new ThinkingSignature(signature));
                break;
            default:
                break;
        }

        _open = null;
    }

    private static bool IsEmptyObject(string json)
    {
        using JsonDocument document = JsonDocument.Parse(json);
        return document.RootElement is { ValueKind: JsonValueKind.Object } root && !root.EnumerateObject().Any();
    }

    private static void Emit(List<ModelEvent> output, string? text, Func<string, ModelEvent> make)
    {
        if (text is { Length: > 0 })
        {
            output.Add(make(text));
        }
    }

    private sealed class Block(int index, Kind kind)
    {
        public int Index { get; } = index;

        public Kind Kind { get; } = kind;

        public string Id { get; init; } = string.Empty;

        public string? Input { get; init; }

        public bool Boundary { get; init; }

        public string? Signature { get; set; }

        public bool Deltas { get; set; }
    }
}
