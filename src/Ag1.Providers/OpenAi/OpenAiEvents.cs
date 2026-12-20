using System.Text.Json;
using Ag1.Contracts.Model;
using Ag1.Domain.Errors;
using Ag1.Providers.Sse;

namespace Ag1.Providers.OpenAi;

/// <summary>
/// Maps the chunks of one OpenAI-compatible response to neutral events (design spec P5.4 contract 6; plan revision
/// 63, design notes C3). Chunks are nameless events until <c>data: [DONE]</c>; tool calls
/// are assembled by index and ended by the finish, whose reason the <see cref="Stop"/> carries once <c>[DONE]</c>
/// arrives, after the usage chunk. It yields at most one <see cref="Error"/>, and after an error or <c>[DONE]</c> it is
/// <see cref="Ended"/>: nothing more is read.
/// </summary>
internal sealed class OpenAiEvents : IEventMapper
{
    private const string Done = "[DONE]";

    /// <summary>A bound on a timing in milliseconds (a year), under which its microseconds fit a long.</summary>
    private const double MaxMilliseconds = 365.0 * 24 * 60 * 60 * 1000;

    private readonly List<Call> _calls = [];
    private Timing? _timing;
    private StopReason? _finish;
    private bool _refused;
    private bool _accounted;
    private long _input;
    private long _output;
    private long _cached;
    private long _reasoning;

    /// <inheritdoc />
    public bool Ended { get; private set; }

    /// <inheritdoc />
    public bool Began { get; private set; }

    /// <summary>Named events, which this protocol does not send, and finish reasons it does not know, ignored (forward compatibility) and counted.</summary>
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
            if (string.Equals(sse.Data, Done, StringComparison.Ordinal))
            {
                Began = true;
                Require(_finish is not null, "[DONE] without a finish reason");
                output.Add(new Stop(_finish!.Value));
                Ended = true;
                return;
            }

            using JsonDocument document = JsonDocument.Parse(sse.Data);
            JsonElement chunk = document.RootElement;
            Require(chunk.ValueKind == JsonValueKind.Object, "a chunk that is not an object");
            if (Member(chunk, "error") is { } error)
            {
                Began = true;
                string? type = error.ValueKind == JsonValueKind.Object ? Text(error, "type") : null;
                (string? words, string? requestId) = ProviderFailure.Describe(chunk);
                Fail(output, ProviderErrors.Classify(status: null, type), words: words, requestId: requestId);
                return;
            }

            if (Member(chunk, "choices") is { } choices)
            {
                Require(choices.ValueKind == JsonValueKind.Array, "choices that are not a list");
                foreach (JsonElement choice in choices.EnumerateArray())
                {
                    Choice(choice, output);
                }
            }

            if (Member(chunk, "usage") is { } usage)
            {
                Account(usage, chunk, output);
            }

            if (Member(chunk, "timings") is { } timings)
            {
                Measure(timings, output);
            }

            if (Member(chunk, "prompt_progress") is { } progress)
            {
                Progress(progress, output);
            }
        }
        catch (Exception malformed) when (malformed is JsonException or InvalidOperationException or KeyNotFoundException or FormatException or OverflowException)
        {
            Fail(output, ErrorCodes.ProviderResponseMalformed);
        }
    }

    /// <inheritdoc />
    public void End(List<ModelEvent> output)
    {
        if (!Ended)
        {
            Fail(output, ErrorCodes.ProviderStreamTruncated);
        }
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

    /// <summary>
    /// The neutral reason for a finish reason. One this adapter does not know never discards a complete answer (audit 2026-12-02,
    /// P8): it is counted as ignored and read from the answer itself, a tool call's when the answer made one and the end of the
    /// turn otherwise. The older <c>function_call</c> is a tool call's.
    /// </summary>
    private StopReason Reason(string reason)
    {
        switch (reason)
        {
            case "stop":
                return StopReason.EndTurn;
            case "tool_calls" or "function_call":
                return StopReason.ToolUse;
            case "length":
                return StopReason.MaxTokens;
            case "content_filter" or "refusal":
                return StopReason.Refusal;
            default:
                Ignored++;
                return _calls.Count > 0 ? StopReason.ToolUse : StopReason.EndTurn;
        }
    }

    private void Choice(JsonElement choice, List<ModelEvent> output)
    {
        Require(choice.ValueKind == JsonValueKind.Object, "a choice that is not an object");
        Require(Member(choice, "index") is not { } index || index.GetInt32() == 0, "a choice other than the first");
        Require(_finish is null, "a choice after the finish");
        if (Member(choice, "delta") is { } delta)
        {
            Delta(delta, output);
        }

        if (Text(choice, "finish_reason") is { } reason)
        {
            // A streamed refusal can end with "stop". It takes priority even if calls were proposed earlier.
            _finish = _refused ? StopReason.Refusal : Reason(reason);
            Began = true;
            foreach (Call call in _calls)
            {
                output.Add(new ToolCallEnd(call.Id));
            }
        }
    }

    private void Delta(JsonElement delta, List<ModelEvent> output)
    {
        Require(delta.ValueKind == JsonValueKind.Object, "a delta that is not an object");
        if (Text(delta, "reasoning_content") is { Length: > 0 } reasoning)
        {
            Began = true;
            output.Add(new ThinkingDelta(reasoning));
        }

        if (Text(delta, "content") is { Length: > 0 } content)
        {
            Began = true;
            output.Add(new TextDelta(content));
        }

        if (Text(delta, "refusal") is { Length: > 0 } refusal)
        {
            Began = true;
            _refused = true;
            output.Add(new TextDelta(refusal));
        }

        if (Member(delta, "tool_calls") is { } calls)
        {
            Require(calls.ValueKind == JsonValueKind.Array, "tool calls that are not a list");
            foreach (JsonElement call in calls.EnumerateArray())
            {
                ToolCall(call, output);
            }
        }
    }

    private void ToolCall(JsonElement call, List<ModelEvent> output)
    {
        Require(call.ValueKind == JsonValueKind.Object, "a tool call that is not an object");
        string? id = Text(call, "id");
        int index = Member(call, "index") is { } given ? given.GetInt32() : IndexOf(id);
        JsonElement? function = Member(call, "function");
        Require(function is not { } named || named.ValueKind == JsonValueKind.Object, "a function that is not an object");
        string? name = function is { } fn ? Text(fn, "name") : null;
        string? arguments = function is { } stated ? Text(stated, "arguments") : null;
        Call known;
        if (index == _calls.Count)
        {
            Require(id is { Length: > 0 } && name is { Length: > 0 }, "a new tool call without its id or name");
            known = new Call(id!, name!);
            _calls.Add(known);
            output.Add(new ToolCallStart(known.Id, known.Name));
        }
        else
        {
            Require(index >= 0 && index < _calls.Count, "a tool call out of order");
            known = _calls[index];
            Require(id is null or { Length: 0 } || string.Equals(id, known.Id, StringComparison.Ordinal), "a tool call changes its id");
            Require(name is null or { Length: 0 } || string.Equals(name, known.Name, StringComparison.Ordinal), "a tool call changes its name");
        }

        Began = true;
        if (arguments is { Length: > 0 })
        {
            output.Add(new ToolCallArgsDelta(known.Id, arguments));
        }
    }

    /// <summary>
    /// The index of a tool call a server sent without one (audit 2026-12-02, P8), as some OpenAI-compatible servers do: the call
    /// with the same id; a new call when the id is new; the last call when there is no id, so that a fragment continues it.
    /// </summary>
    private int IndexOf(string? id)
    {
        if (id is not { Length: > 0 })
        {
            Require(_calls.Count > 0, "a tool call without an index or an id, before any call");
            return _calls.Count - 1;
        }

        int known = _calls.FindIndex(call => string.Equals(call.Id, id, StringComparison.Ordinal));
        return known >= 0 ? known : _calls.Count;
    }

    /// <summary>
    /// Usage as cumulative figures: what they add since the last ones is emitted; a figure that falls is malformed. The cached input is
    /// <c>prompt_tokens_details.cached_tokens</c>, DeepSeek's <c>prompt_cache_hit_tokens</c>, or llama.cpp's <c>timings.cache_n</c>. The
    /// reasoning is <c>completion_tokens_details.reasoning_tokens</c>; a provider whose <c>total_tokens</c> adds it to the completion
    /// tokens (xAI, as its example shows) counts it outside them, so it is added to the output, which here always holds it (cost meter
    /// of 2026-12-03).
    /// </summary>
    private void Account(JsonElement usage, JsonElement chunk, List<ModelEvent> output)
    {
        Require(usage.ValueKind == JsonValueKind.Object, "usage that is not an object");
        long input = Member(usage, "prompt_tokens")?.GetInt64() ?? _input;
        long completion = Member(usage, "completion_tokens")?.GetInt64() ?? -1;
        long? reasoned = Member(usage, "completion_tokens_details") is { ValueKind: JsonValueKind.Object } said ? Member(said, "reasoning_tokens")?.GetInt64() : null;
        long reasoning = reasoned ?? _reasoning;
        bool apart = completion >= 0 && reasoning > 0 && Member(usage, "total_tokens")?.GetInt64() is { } total && Member(usage, "prompt_tokens")?.GetInt64() is { } prompt
            && total == prompt + completion + reasoning;
        long produced = completion < 0 ? _output : apart ? completion + reasoning : completion;
        long cached = (Member(usage, "prompt_tokens_details") is { ValueKind: JsonValueKind.Object } details ? Member(details, "cached_tokens")?.GetInt64() : null)
            ?? Member(usage, "prompt_cache_hit_tokens")?.GetInt64()
            ?? (Member(chunk, "timings") is { ValueKind: JsonValueKind.Object } timings ? Member(timings, "cache_n")?.GetInt64() : null)
            ?? _cached;
        reasoning = Math.Min(reasoning, produced);
        Require(input >= _input && produced >= _output && cached >= _cached && reasoning >= _reasoning, "a usage figure falls");
        if (!_accounted || input != _input || produced != _output || cached != _cached || reasoning != _reasoning)
        {
            output.Add(new Usage(checked((int)(input - _input)), checked((int)(produced - _output)), checked((int)(cached - _cached)), Reasoning: checked((int)(reasoning - _reasoning))));
        }

        (_accounted, _input, _output, _cached, _reasoning) = (true, input, produced, cached, reasoning);
    }

    /// <summary>
    /// llama.cpp's own figures for the request (plan revision 75, C18), emitted when they change. A <c>timings</c> member
    /// that is not whole, or holds a negative figure, is left out: it is a display figure, never a reason to lose an answer.
    /// </summary>
    private void Measure(JsonElement timings, List<ModelEvent> output)
    {
        if (timings.ValueKind != JsonValueKind.Object
            || Count(timings, "prompt_n") is not { } prompt
            || Micros(timings, "prompt_ms") is not { } promptMicros
            || Count(timings, "predicted_n") is not { } generated
            || Micros(timings, "predicted_ms") is not { } generatedMicros)
        {
            return;
        }

        var timing = new Timing(prompt, promptMicros, generated, generatedMicros);
        if (timing != _timing)
        {
            output.Add(timing);
            _timing = timing;
        }
    }

    /// <summary>
    /// llama.cpp's <c>prompt_progress</c> (the second live campaign of 2026-12-04): how far it has read the prompt, for the running line.
    /// One that is not whole, or does not add up, is left out, as a timing is.
    /// </summary>
    private static void Progress(JsonElement progress, List<ModelEvent> output)
    {
        if (progress.ValueKind == JsonValueKind.Object
            && Count(progress, "total") is { } total
            && Count(progress, "processed") is { } processed
            && Count(progress, "cache") is { } cache
            && processed <= total && cache <= total)
        {
            output.Add(new PromptProgress(processed, total, cache));
        }
    }

    private static int? Count(JsonElement element, string name) =>
        Member(element, name) is { ValueKind: JsonValueKind.Number } value && value.TryGetInt32(out int count) && count >= 0 ? count : null;

    private static long? Micros(JsonElement element, string name) =>
        Member(element, name) is { ValueKind: JsonValueKind.Number } value && value.TryGetDouble(out double ms) && ms >= 0 && ms < MaxMilliseconds ? (long)Math.Round(ms * 1000) : null;

    private sealed record Call(string Id, string Name);
}
