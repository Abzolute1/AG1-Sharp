using System.Buffers;
using System.Globalization;
using System.Text;
using System.Text.Json;
using Ag1.Contracts.Model;
using Ag1.Domain.Errors;
using Ag1.Providers.Sse;

namespace Ag1.Providers.Gemini;

/// <summary>
/// Maps the chunks of one Gemini <c>streamGenerateContent</c> response to neutral events (native adapters of 2026-12-03; never
/// live-verified). Each nameless event holds one whole response chunk: the parts of the first candidate in order, a thought summary
/// as reasoning, a function call whole, and a thought signature as an opaque block just before the part it came on. There is no
/// terminal event: the stream ends after the chunk with the finish reason, and the <see cref="Stop"/> is given then. It yields at
/// most one <see cref="Error"/>, and after an error or the end it is <see cref="Ended"/>: nothing more is read.
/// </summary>
internal sealed class GeminiEvents : IEventMapper
{
    private readonly string _nonce;
    private int _minted;
    private bool _called;
    private StopReason? _finish;
    private bool _accounted;
    private long _prompt;
    private long _toolPrompt;
    private long _candidates;
    private long _thoughts;
    private long _cached;

    /// <summary>
    /// A mapper whose ids for calls Gemini gave none are <see cref="GeminiRequest.MintedIdPrefix"/>, then <paramref name="nonce"/>,
    /// then the call's count in the answer: a fresh nonce for each response keeps them unique across a session.
    /// </summary>
    public GeminiEvents(string nonce)
    {
        ArgumentException.ThrowIfNullOrEmpty(nonce);
        _nonce = nonce;
    }

    /// <inheritdoc />
    public bool Ended { get; private set; }

    /// <inheritdoc />
    public bool Began { get; private set; }

    /// <summary>
    /// Named events, which this protocol does not send, candidates after the first, parts of kinds this adapter does not know and
    /// finish reasons it does not know, ignored (forward compatibility) and counted.
    /// </summary>
    public int Ignored { get; private set; }

    /// <inheritdoc />
    public void Map(SseEvent sse, List<ModelEvent> output)
    {
        if (Ended)
        {
            return;
        }

        if (!string.Equals(sse.Event, "message", StringComparison.Ordinal))
        {
            Ignored++;
            return;
        }

        try
        {
            using JsonDocument document = JsonDocument.Parse(sse.Data);
            JsonElement chunk = document.RootElement;
            Require(chunk.ValueKind == JsonValueKind.Object, "a chunk that is not an object");
            if (Member(chunk, "error") is { } error)
            {
                Began = true;
                int? code = error.ValueKind == JsonValueKind.Object && Member(error, "code") is { ValueKind: JsonValueKind.Number } number && number.TryGetInt32(out int status) ? status : null;
                (string? words, string? requestId) = ProviderFailure.Describe(chunk);
                Fail(output, ProviderErrors.Classify(code, type: null), words: words, requestId: requestId);
                return;
            }

            if (Member(chunk, "candidates") is { } candidates)
            {
                Require(candidates.ValueKind == JsonValueKind.Array, "candidates that are not a list");
                int index = 0;
                foreach (JsonElement candidate in candidates.EnumerateArray())
                {
                    if (index++ == 0)
                    {
                        Candidate(candidate, output);
                    }
                    else
                    {
                        Ignored++;
                    }
                }
            }
            else if (Member(chunk, "promptFeedback") is { } feedback)
            {
                Require(feedback.ValueKind == JsonValueKind.Object, "prompt feedback that is not an object");
                if (Text(feedback, "blockReason") is { Length: > 0 })
                {
                    // The prompt itself was blocked: no candidate comes, and the answer is a refusal.
                    Began = true;
                    _finish ??= StopReason.Refusal;
                }
            }

            if (!Ended && Member(chunk, "usageMetadata") is { } usage)
            {
                Account(usage, output);
            }
        }
        catch (Exception malformed) when (malformed is JsonException or InvalidOperationException or KeyNotFoundException or FormatException or OverflowException)
        {
            Fail(output, ErrorCodes.ProviderResponseMalformed);
        }
    }

    /// <summary>The stream ended: after a finish reason that is the answer's stop; without one, a truncated response.</summary>
    public void End(List<ModelEvent> output)
    {
        if (Ended)
        {
            return;
        }

        if (_finish is { } reason)
        {
            output.Add(new Stop(reason));
            Ended = true;
            return;
        }

        Fail(output, ErrorCodes.ProviderStreamTruncated);
    }

    /// <inheritdoc />
    public void Fail(List<ModelEvent> output, ErrorCode code, int? retryAfterMs = null, string? words = null, string? requestId = null)
    {
        if (!Ended)
        {
            output.Add(new Error(code.Class, code.Value, retryAfterMs, words, requestId));
            Ended = true;
        }
    }

    /// <summary>The member, or null when it is absent or JSON null.</summary>
    private static JsonElement? Member(JsonElement element, string name) =>
        element.TryGetProperty(name, out JsonElement value) && value.ValueKind != JsonValueKind.Null ? value : null;

    /// <summary>The string member, or null when it is absent or JSON null; any other kind is malformed.</summary>
    private static string? Text(JsonElement element, string name) => Member(element, name) switch
    {
        null => null,
        { ValueKind: JsonValueKind.String } text => text.GetString(),
        _ => throw new FormatException(name),
    };

    private static void Require(bool condition, string problem)
    {
        if (!condition)
        {
            throw new FormatException(problem);
        }
    }

    /// <summary>A thought signature as the opaque block that keeps it: exactly <c>{"thoughtSignature":"..."}</c>.</summary>
    private static string SignatureJson(string signature)
    {
        var buffer = new ArrayBufferWriter<byte>();
        using (var writer = new Utf8JsonWriter(buffer))
        {
            writer.WriteStartObject();
            writer.WriteString(ProviderJson.GeminiSignature, signature);
            writer.WriteEndObject();
        }

        return Encoding.UTF8.GetString(buffer.WrittenSpan);
    }

    private static bool IsEmptyObject(JsonElement element) => element.ValueKind == JsonValueKind.Object && !element.EnumerateObject().Any();

    private void Candidate(JsonElement candidate, List<ModelEvent> output)
    {
        Require(candidate.ValueKind == JsonValueKind.Object, "a candidate that is not an object");
        if (Member(candidate, "content") is { } content)
        {
            Require(content.ValueKind == JsonValueKind.Object, "content that is not an object");
            if (Member(content, "parts") is { } parts)
            {
                Require(parts.ValueKind == JsonValueKind.Array, "parts that are not a list");
                foreach (JsonElement part in parts.EnumerateArray())
                {
                    Part(part, output);
                }
            }
        }

        if (Text(candidate, "finishReason") is { } reason && _finish is null)
        {
            Began = true;
            Finish(reason, output);
        }
    }

    private void Part(JsonElement part, List<ModelEvent> output)
    {
        Require(part.ValueKind == JsonValueKind.Object, "a part that is not an object");
        string? signature = Text(part, ProviderJson.GeminiSignature);
        JsonElement? call = Member(part, "functionCall");
        string? text = Text(part, "text");

        // Once the answer has finished, a later chunk may still repeat an empty part; anything more is not this answer's.
        Require(_finish is null || (signature is null or { Length: 0 } && call is null && text is null or { Length: 0 }), "a part after the finish");
        if (signature is { Length: > 0 })
        {
            // Before the part's own events, so that the answer keeps it just before the block it belongs to.
            Began = true;
            output.Add(new OpaqueContent(SignatureJson(signature)));
        }

        bool thought = Member(part, "thought") switch
        {
            null => false,
            { ValueKind: JsonValueKind.True } => true,
            { ValueKind: JsonValueKind.False } => false,
            _ => throw new FormatException("thought"),
        };

        if (call is { } function)
        {
            Call(function, output);
        }
        else if (text is not null)
        {
            if (text.Length > 0)
            {
                Began = true;
                output.Add(thought ? new ThinkingDelta(text) : new TextDelta(text));
            }
        }
        else if (!thought && Member(part, "inlineData") is { ValueKind: JsonValueKind.Object } inline && Text(inline, "data") is { Length: > 0 } data)
        {
            // An image the model returned itself (images out of 2026-12-05, D-P8-112): the Host keeps its bytes and shows it with the answer.
            Began = true;
            output.Add(new ImageOutput(Text(inline, "mimeType") ?? string.Empty, data));
        }
        else if (signature is null)
        {
            // Code and its results, and any kind to come: not asked for, so not this adapter's.
            Ignored++;
        }
    }

    /// <summary>A function call, which Gemini sends whole: its start, its arguments unless they are empty, and its end.</summary>
    private void Call(JsonElement call, List<ModelEvent> output)
    {
        Require(call.ValueKind == JsonValueKind.Object, "a function call that is not an object");
        string? name = Text(call, "name");
        Require(name is { Length: > 0 }, "a function call without a name");
        JsonElement? args = Member(call, "args");
        Require(args is not { } given || given.ValueKind == JsonValueKind.Object, "a function call whose arguments are not an object");
        string id = Text(call, "id") is { Length: > 0 } stated
            ? stated
            : GeminiRequest.MintedIdPrefix + _nonce + "-" + (++_minted).ToString(CultureInfo.InvariantCulture);
        Began = true;
        _called = true;
        output.Add(new ToolCallStart(id, name!));
        if (args is { } arguments && !IsEmptyObject(arguments))
        {
            output.Add(new ToolCallArgsDelta(id, arguments.GetRawText()));
        }

        output.Add(new ToolCallEnd(id));
    }

    /// <summary>
    /// The neutral reason for a finish reason, kept for the end of the stream, or the answer's one error. A reason this adapter does
    /// not know never discards a complete answer (audit 2026-12-02, P8): it is counted as ignored and read from the answer itself, a
    /// tool call's when the answer made one and the end of the turn otherwise. The reasons that say the model's own output went wrong
    /// are a malformed response, named in words, since retrying may well give a good one.
    /// </summary>
    private void Finish(string reason, List<ModelEvent> output)
    {
        switch (reason)
        {
            case "STOP":
                _finish = _called ? StopReason.ToolUse : StopReason.EndTurn;
                break;
            case "MAX_TOKENS":
                _finish = StopReason.MaxTokens;
                break;
            case "SAFETY" or "RECITATION" or "LANGUAGE" or "BLOCKLIST" or "PROHIBITED_CONTENT" or "SPII"
                or "IMAGE_SAFETY" or "IMAGE_PROHIBITED_CONTENT" or "IMAGE_RECITATION" or "IMAGE_OTHER":
                _finish = StopReason.Refusal;
                break;
            case "MALFORMED_FUNCTION_CALL":
                Fail(output, ErrorCodes.ProviderResponseMalformed, words: "Gemini stopped because the model wrote a tool call that was not valid.");
                break;
            case "UNEXPECTED_TOOL_CALL":
                Fail(output, ErrorCodes.ProviderResponseMalformed, words: "Gemini stopped because the model called a tool it was not offered.");
                break;
            case "TOO_MANY_TOOL_CALLS":
                Fail(output, ErrorCodes.ProviderResponseMalformed, words: "Gemini stopped because the model made too many tool calls in one answer.");
                break;
            case "MISSING_THOUGHT_SIGNATURE":
                Fail(output, ErrorCodes.ProviderResponseMalformed, words: "Gemini stopped because the conversation sent back lacked a signature it needs for the model's earlier reasoning.");
                break;
            case "MALFORMED_RESPONSE":
                Fail(output, ErrorCodes.ProviderResponseMalformed, words: "Gemini stopped because the model's answer was not well formed.");
                break;
            default:
                Ignored++;
                _finish = _called ? StopReason.ToolUse : StopReason.EndTurn;
                break;
        }
    }

    /// <summary>
    /// Usage as cumulative figures: what they add since the last ones is emitted; a figure that falls is malformed. The prompt's count
    /// holds its cached part, and the tool-use prompt is input too; the output is the candidates' tokens and the thoughts', which
    /// Gemini counts apart.
    /// </summary>
    private void Account(JsonElement usage, List<ModelEvent> output)
    {
        Require(usage.ValueKind == JsonValueKind.Object, "usage that is not an object");
        long prompt = Figure(usage, "promptTokenCount", _prompt);
        long toolPrompt = Figure(usage, "toolUsePromptTokenCount", _toolPrompt);
        long candidates = Figure(usage, "candidatesTokenCount", _candidates);
        long thoughts = Figure(usage, "thoughtsTokenCount", _thoughts);
        long cached = Figure(usage, "cachedContentTokenCount", _cached);
        Require(prompt >= _prompt && toolPrompt >= _toolPrompt && candidates >= _candidates && thoughts >= _thoughts && cached >= _cached, "a usage figure falls");
        if (!_accounted || prompt != _prompt || toolPrompt != _toolPrompt || candidates != _candidates || thoughts != _thoughts || cached != _cached)
        {
            output.Add(new Usage(
                checked((int)(prompt - _prompt + toolPrompt - _toolPrompt)),
                checked((int)(candidates - _candidates + thoughts - _thoughts)),
                checked((int)(cached - _cached)),
                Reasoning: checked((int)(thoughts - _thoughts))));
        }

        (_accounted, _prompt, _toolPrompt, _candidates, _thoughts, _cached) = (true, prompt, toolPrompt, candidates, thoughts, cached);
    }

    /// <summary>A count of the usage, or <paramref name="last"/> when this chunk leaves it out; a negative count is malformed.</summary>
    private static long Figure(JsonElement usage, string name, long last)
    {
        long figure = Member(usage, name)?.GetInt64() ?? last;
        Require(figure >= 0, "a negative usage figure");
        return figure;
    }
}
