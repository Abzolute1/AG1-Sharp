using System.Text.Json;
using Ag1.Contracts.Model;
using Ag1.Domain.Errors;
using Ag1.Providers.Sse;

namespace Ag1.Providers.OpenAiResponses;

/// <summary>
/// Maps the SSE events of one OpenAI Responses answer to neutral events (native adapters of 2026-12-03; never live-verified). Each
/// event is named by its <c>type</c>. Output items are tracked by their index: a function call starts when its item is added and
/// ends when its item is done; a reasoning item, complete with its encrypted content once done, becomes an opaque block that only
/// this wire sends back. <c>response.completed</c> and <c>response.incomplete</c> carry the usage and the stop;
/// <c>response.failed</c> and <c>error</c> are the one <see cref="Error"/>. After any of them it is <see cref="Ended"/>: nothing more
/// is read.
/// </summary>
internal sealed class ResponsesEvents : IEventMapper
{
    private readonly Dictionary<int, Item> _items = [];
    private bool _called;
    private bool _refused;

    private enum Kind
    {
        Call,
        Reasoning,
        Image,
        Other,
    }

    /// <inheritdoc />
    public bool Ended { get; private set; }

    /// <inheritdoc />
    public bool Began { get; private set; }

    /// <summary>Events, output items and reasons of incompleteness this adapter does not know, ignored (forward compatibility) and counted.</summary>
    public int Ignored { get; private set; }

    /// <inheritdoc />
    public void Map(SseEvent sse, List<ModelEvent> output)
    {
        if (Ended)
        {
            return;
        }

        try
        {
            using JsonDocument document = JsonDocument.Parse(sse.Data);
            JsonElement data = document.RootElement;
            Require(data.ValueKind == JsonValueKind.Object, "an event that is not an object");
            string type = Text(data, "type") ?? throw new FormatException("an event without a type");
            string name = string.Equals(sse.Event, "message", StringComparison.Ordinal) ? type : sse.Event;
            Require(string.Equals(type, name, StringComparison.Ordinal), "an event whose type is not its name");
            Dispatch(name, data, output);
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

    /// <summary>The object member; absent, null or any other kind is malformed.</summary>
    private static JsonElement Object(JsonElement element, string name) =>
        Member(element, name) is { ValueKind: JsonValueKind.Object } value ? value : throw new FormatException(name);

    private static void Require(bool condition, string problem)
    {
        if (!condition)
        {
            throw new FormatException(problem);
        }
    }

    private static void Emit(List<ModelEvent> output, string? text, Func<string, ModelEvent> make)
    {
        if (text is { Length: > 0 })
        {
            output.Add(make(text));
        }
    }

    private void Dispatch(string name, JsonElement data, List<ModelEvent> output)
    {
        switch (name)
        {
            case "response.image_generation_call.in_progress" or "response.image_generation_call.generating"
                or "response.image_generation_call.partial_image" or "response.image_generation_call.completed":
                // Only the output_item.done result is a finished image, never a progress preview.
                break;
            case "response.created" or "response.in_progress" or "response.queued":
                break;
            case "response.output_item.added":
                Added(data, output);
                break;
            case "response.output_item.done":
                Done(data, output);
                break;
            case "response.output_text.delta":
                Emit(output, Text(data, "delta"), static said => new TextDelta(said));
                break;
            case "response.refusal.delta":
                _refused = true;
                Emit(output, Text(data, "delta"), static said => new TextDelta(said));
                break;
            case "response.reasoning_summary_text.delta" or "response.reasoning_text.delta":
                Emit(output, Text(data, "delta"), static thought => new ThinkingDelta(thought));
                break;
            case "response.reasoning_summary_part.added":
                // A summary's later parts each begin a paragraph of their own, as the provider shows them.
                if (Member(data, "summary_index")?.GetInt32() is > 0)
                {
                    output.Add(new ThinkingDelta("\n\n"));
                }

                break;
            case "response.function_call_arguments.delta":
                Item call = Open(data, Kind.Call);
                call.Deltas = true;
                Emit(output, Text(data, "delta"), fragment => new ToolCallArgsDelta(call.CallId, fragment));
                break;

            // What these say the events before them already said in parts.
            case "response.content_part.added" or "response.content_part.done" or "response.output_text.done" or "response.refusal.done"
                or "response.function_call_arguments.done" or "response.reasoning_summary_part.done" or "response.reasoning_summary_text.done"
                or "response.reasoning_text.done":
                break;
            case "response.completed":
                Finish(data, output, complete: true);
                break;
            case "response.incomplete":
                Finish(data, output, complete: false);
                break;
            case "response.failed":
                Began = true;
                JsonElement failed = Object(data, "response");
                string? code = Member(failed, "error") is { ValueKind: JsonValueKind.Object } error ? Text(error, "code") : null;
                (string? words, string? requestId) = ProviderFailure.Describe(failed);
                Fail(output, ProviderErrors.Classify(status: null, code), words: words, requestId: requestId);
                break;
            case "error":
                Began = true;
                Fail(output, ProviderErrors.Classify(status: null, Text(data, "code")), words: ProviderFailure.Clean(Text(data, "message")));
                break;
            default:
                Ignored++;
                break;
        }
    }

    /// <summary>The stop of a completed answer: a tool call's when it made one, a refusal's when it refused, the end of the turn otherwise.</summary>
    private StopReason Completed() => _called ? StopReason.ToolUse : _refused ? StopReason.Refusal : StopReason.EndTurn;

    /// <summary>
    /// The stop of an incomplete answer, by its reason. A reason this adapter does not know, or none, never discards the answer
    /// (audit 2026-12-02, P8): it is counted as ignored and read from the answer itself, a tool call's when it made one and the end
    /// of the turn otherwise.
    /// </summary>
    private StopReason Incomplete(string? reason)
    {
        switch (reason)
        {
            case "max_output_tokens":
                return StopReason.MaxTokens;
            case "content_filter":
                return StopReason.Refusal;
            default:
                Ignored++;
                return _called ? StopReason.ToolUse : StopReason.EndTurn;
        }
    }

    /// <summary>
    /// The usage and the stop. A completed answer has every item done; an incomplete one may stop inside an item, and then its open
    /// calls end where they stopped, as Chat Completions ends them at its length limit, and an open reasoning item, never complete, is
    /// left out.
    /// </summary>
    private void Finish(JsonElement data, List<ModelEvent> output, bool complete)
    {
        Began = true;
        JsonElement response = Object(data, "response");
        List<Item> open = [.. _items.Where(static item => !item.Value.Closed).OrderBy(static item => item.Key).Select(static item => item.Value)];
        Require(!complete || open.Count == 0, "the answer completes while an output item is open");
        string? why = complete ? null : Member(response, "incomplete_details") is { } details ? Text(details, "reason") : null;
        Usage? usage = Member(response, "usage") is { } figures ? ResponsesUsage.Read(figures) : null;

        // Everything is read before anything is emitted: a malformed figure is the answer's one error and nothing else.
        StopReason stop = complete ? Completed() : Incomplete(why);
        foreach (Item item in open.Where(static item => item.Kind == Kind.Call))
        {
            output.Add(new ToolCallEnd(item.CallId));
        }

        if (usage is not null)
        {
            output.Add(usage);
        }

        output.Add(new Stop(stop));
        Ended = true;
    }

    /// <summary>An output item is added at an index not used before: a call starts; content has begun.</summary>
    private void Added(JsonElement data, List<ModelEvent> output)
    {
        Began = true;
        int index = Member(data, "output_index")?.GetInt32() ?? throw new FormatException("an item without its index");
        Require(index >= 0 && !_items.ContainsKey(index), "an item added twice");
        JsonElement item = Object(data, "item");
        string type = Text(item, "type") ?? throw new FormatException("an item without a type");
        switch (type)
        {
            case "function_call":
                string id = Text(item, "call_id") is { Length: > 0 } callId ? callId : throw new FormatException("a call without its id");
                string name = Text(item, "name") is { Length: > 0 } named ? named : throw new FormatException("a call without its name");
                _items[index] = new Item(Kind.Call, id, name);
                output.Add(new ToolCallStart(id, name));
                _called = true;
                break;
            case "reasoning":
                _items[index] = new Item(Kind.Reasoning, string.Empty, string.Empty);
                break;
            case "image_generation_call":
                _items[index] = new Item(Kind.Image, Text(item, "id") ?? string.Empty, string.Empty);
                output.Add(new ImageRendering());
                break;
            case "message":
                _items[index] = new Item(Kind.Other, string.Empty, string.Empty);
                break;
            default:
                // An item of a kind this adapter never asks for, such as a hosted tool's call: nothing of it is shown or sent back.
                Ignored++;
                _items[index] = new Item(Kind.Other, string.Empty, string.Empty);
                break;
        }
    }

    /// <summary>An output item is done: a call ends, a reasoning item becomes its opaque block, any other item closes.</summary>
    private void Done(JsonElement data, List<ModelEvent> output)
    {
        JsonElement item = Object(data, "item");
        Item known = Find(data);
        known.Closed = true;
        switch (known.Kind)
        {
            case Kind.Call:
                Require(Text(item, "call_id") is not { } id || string.Equals(id, known.CallId, StringComparison.Ordinal), "a call changes its id");
                Require(Text(item, "name") is not { } name || string.Equals(name, known.Name, StringComparison.Ordinal), "a call changes its name");

                // The arguments of a call that streamed none are the ones its finished item holds.
                if (!known.Deltas)
                {
                    Emit(output, Text(item, "arguments"), arguments => new ToolCallArgsDelta(known.CallId, arguments));
                }

                output.Add(new ToolCallEnd(known.CallId));
                break;
            case Kind.Reasoning:
                Require(string.Equals(Text(item, "type"), "reasoning", StringComparison.Ordinal), "a reasoning item changes its type");

                // The item exactly as it arrived when done, its encrypted content complete, to be sent back verbatim.
                output.Add(new OpaqueContent(item.GetRawText()));
                break;
            case Kind.Image:
                Require(string.Equals(Text(item, "type"), "image_generation_call", StringComparison.Ordinal), "an image item changes its type");
                Require(known.CallId.Length == 0 || string.Equals(Text(item, "id"), known.CallId, StringComparison.Ordinal), "an image item changes its id");
                if ((Text(item, "status") is null or "completed") && Text(item, "result") is { Length: > 0 } image)
                {
                    output.Add(new ImageOutput("image/" + (Text(item, "output_format") ?? "png"), image));
                }

                break;
        }
    }

    /// <summary>The open item an event names by its <c>output_index</c>, which must be of <paramref name="kind"/>.</summary>
    private Item Open(JsonElement data, Kind kind)
    {
        Item known = Find(data);
        Require(known.Kind == kind, "an event for an item of another kind");
        return known;
    }

    /// <summary>The open item an event names by its <c>output_index</c>; an item never added, or already done, is malformed.</summary>
    private Item Find(JsonElement data)
    {
        int index = Member(data, "output_index")?.GetInt32() ?? throw new FormatException("an event without its item's index");
        Require(_items.TryGetValue(index, out Item? known) && !known.Closed, "an event for an item that is not open");
        return known!;
    }

    private sealed class Item(Kind kind, string callId, string name)
    {
        public Kind Kind { get; } = kind;

        public string CallId { get; } = callId;

        public string Name { get; } = name;

        public bool Deltas { get; set; }

        public bool Closed { get; set; }
    }
}
