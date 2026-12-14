using System.Globalization;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using Ag1.Contracts.Model;
using Ag1.Domain.Providers;

namespace Ag1.Testing.Providers;

/// <summary>
/// Writes a neutral answer as a provider's event stream (plan revision 68, design notes C5):
/// text, tool calls with their argument deltas, the stop reason, and usage with cached input, each as the protocol
/// streams it. Anthropic's usage is split as its stream reports it: the input with the message's start, the output
/// with its end. The OpenAI-compatible stream ends every call at the finish, and reports usage in a last chunk with no
/// choices. Any other event is refused.
/// </summary>
public static class SseScript
{
    /// <summary>The <c>created</c> of every OpenAI-compatible chunk.</summary>
    public const long Created = 1_763_600_000;

    private static readonly JsonWriterOptions Writing = new() { Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping };

    /// <summary>The answer as <paramref name="protocol"/> streams it.</summary>
    public static string For(ProviderProtocol protocol, IReadOnlyList<ModelEvent> answer, string model) =>
        protocol == ProviderProtocol.Anthropic ? Anthropic(answer, model) : OpenAi(answer, model);

    /// <summary>The answer as the Messages API streams it.</summary>
    /// <exception cref="ArgumentException">An event or a stop the writer does not write.</exception>
    /// <exception cref="InvalidOperationException">An answer without exactly one stop, or a call's event outside it.</exception>
    public static string Anthropic(IReadOnlyList<ModelEvent> answer, string model)
    {
        ArgumentNullException.ThrowIfNull(answer);
        (int input, int output, int cached) = Totals(answer);
        var writer = new AnthropicWriter(model, input, output, cached);
        StopReason? stop = null;
        foreach (ModelEvent one in answer)
        {
            switch (one)
            {
                case TextDelta text:
                    writer.Text(text.Text);
                    break;
                case ToolCallStart call:
                    writer.Call(call.Id, call.Name);
                    break;
                case ToolCallArgsDelta args:
                    writer.Arguments(args.Id, args.Delta);
                    break;
                case ToolCallEnd end:
                    writer.End(end.Id);
                    break;
                case Usage:
                    break;
                case Stop ended:
                    Require(stop is null, "a second stop");
                    stop = ended.Reason;
                    break;
                default:
                    throw new ArgumentException($"The writer does not write {one.GetType().Name}.", nameof(answer));
            }
        }

        Require(stop is not null, "no stop");
        return writer.Finish(stop switch
        {
            StopReason.EndTurn => "end_turn",
            StopReason.ToolUse => "tool_use",
            StopReason.MaxTokens => "max_tokens",
            _ => throw new ArgumentException($"The writer does not write the stop {stop}.", nameof(answer)),
        });
    }

    /// <summary>The answer as an OpenAI-compatible chat completion streams it.</summary>
    /// <exception cref="ArgumentException">An event or a stop the writer does not write.</exception>
    /// <exception cref="InvalidOperationException">An answer without exactly one stop, or a call's event outside it.</exception>
    public static string OpenAi(IReadOnlyList<ModelEvent> answer, string model)
    {
        ArgumentNullException.ThrowIfNull(answer);
        (int input, int output, int cached) = Totals(answer);
        var sse = new StringBuilder();
        Chunk(sse, model, json => json.WriteString("role", "assistant"), finish: null);
        var calls = new List<string>();
        StopReason? stop = null;
        foreach (ModelEvent one in answer)
        {
            switch (one)
            {
                case TextDelta text:
                    Chunk(sse, model, json => json.WriteString("content", text.Text), finish: null);
                    break;
                case ToolCallStart call:
                    calls.Add(call.Id);
                    int started = calls.Count - 1;
                    Chunk(sse, model, json => ToolCall(json, started, call.Id, call.Name, string.Empty), finish: null);
                    break;
                case ToolCallArgsDelta args:
                    int at = calls.IndexOf(args.Id);
                    Require(at >= 0, $"arguments of '{args.Id}' before its call");
                    Chunk(sse, model, json => ToolCall(json, at, id: null, name: null, args.Delta), finish: null);
                    break;
                case ToolCallEnd end:
                    Require(calls.Contains(end.Id), $"the end of '{end.Id}' before its call");
                    break;
                case Usage:
                    break;
                case Stop ended:
                    Require(stop is null, "a second stop");
                    stop = ended.Reason;
                    break;
                default:
                    throw new ArgumentException($"The writer does not write {one.GetType().Name}.", nameof(answer));
            }
        }

        Require(stop is not null, "no stop");
        Chunk(sse, model, static _ => { }, stop switch
        {
            StopReason.EndTurn => "stop",
            StopReason.ToolUse => "tool_calls",
            StopReason.MaxTokens => "length",
            _ => throw new ArgumentException($"The writer does not write the stop {stop}.", nameof(answer)),
        });
        Data(sse, json =>
        {
            Head(json, model);
            json.WriteStartArray("choices");
            json.WriteEndArray();
            json.WriteStartObject("usage");
            json.WriteNumber("prompt_tokens", input);
            json.WriteNumber("completion_tokens", output);
            json.WriteNumber("total_tokens", input + output);
            if (cached > 0)
            {
                json.WriteStartObject("prompt_tokens_details");
                json.WriteNumber("cached_tokens", cached);
                json.WriteEndObject();
            }

            json.WriteEndObject();
        });
        sse.Append("data: [DONE]\n\n");
        return sse.ToString();
    }

    private static (int Input, int Output, int Cached) Totals(IReadOnlyList<ModelEvent> answer)
    {
        Usage[] usage = [.. answer.OfType<Usage>()];
        return (usage.Sum(static one => one.Input), usage.Sum(static one => one.Output), usage.Sum(static one => one.CachedInput));
    }

    private static void ToolCall(Utf8JsonWriter json, int index, string? id, string? name, string arguments)
    {
        json.WriteStartArray("tool_calls");
        json.WriteStartObject();
        json.WriteNumber("index", index);
        if (id is not null)
        {
            json.WriteString("id", id);
            json.WriteString("type", "function");
        }

        json.WriteStartObject("function");
        if (name is not null)
        {
            json.WriteString("name", name);
        }

        json.WriteString("arguments", arguments);
        json.WriteEndObject();
        json.WriteEndObject();
        json.WriteEndArray();
    }

    private static void Chunk(StringBuilder sse, string model, Action<Utf8JsonWriter> delta, string? finish) => Data(sse, json =>
    {
        Head(json, model);
        json.WriteStartArray("choices");
        json.WriteStartObject();
        json.WriteNumber("index", 0);
        json.WriteStartObject("delta");
        delta(json);
        json.WriteEndObject();
        if (finish is null)
        {
            json.WriteNull("finish_reason");
        }
        else
        {
            json.WriteString("finish_reason", finish);
        }

        json.WriteEndObject();
        json.WriteEndArray();
    });

    private static void Head(Utf8JsonWriter json, string model)
    {
        json.WriteString("id", "chatcmpl-1");
        json.WriteString("object", "chat.completion.chunk");
        json.WriteNumber("created", Created);
        json.WriteString("model", model);
    }

    private static void Event(StringBuilder sse, string name, Action<Utf8JsonWriter> body)
    {
        sse.Append("event: ").Append(name).Append('\n');
        Data(sse, body);
    }

    private static void Data(StringBuilder sse, Action<Utf8JsonWriter> body)
    {
        using var buffer = new MemoryStream();
        using (var json = new Utf8JsonWriter(buffer, Writing))
        {
            json.WriteStartObject();
            body(json);
            json.WriteEndObject();
        }

        sse.Append("data: ").Append(Encoding.UTF8.GetString(buffer.ToArray())).Append("\n\n");
    }

    private static void Require(bool holds, string what)
    {
        if (!holds)
        {
            throw new InvalidOperationException(string.Create(CultureInfo.InvariantCulture, $"The answer cannot be written: {what}."));
        }
    }

    /// <summary>The Messages API's events of one answer, block by block.</summary>
    private sealed class AnthropicWriter
    {
        private readonly StringBuilder _sse = new();
        private readonly int _output;
        private int _index = -1;
        private string? _open;

        public AnthropicWriter(string model, int input, int output, int cached)
        {
            _output = output;
            Event(_sse, "message_start", json =>
            {
                json.WriteString("type", "message_start");
                json.WriteStartObject("message");
                json.WriteString("id", "msg_01");
                json.WriteString("type", "message");
                json.WriteString("role", "assistant");
                json.WriteString("model", model);
                json.WriteStartArray("content");
                json.WriteEndArray();
                json.WriteNull("stop_reason");
                json.WriteNull("stop_sequence");
                json.WriteStartObject("usage");
                json.WriteNumber("input_tokens", input - cached);
                json.WriteNumber("output_tokens", Math.Min(1, output));
                if (cached > 0)
                {
                    json.WriteNumber("cache_read_input_tokens", cached);
                }

                json.WriteEndObject();
                json.WriteEndObject();
            });
        }

        public void Text(string text)
        {
            if (_open is not "text")
            {
                Open("text", static json =>
                {
                    json.WriteString("type", "text");
                    json.WriteString("text", string.Empty);
                });
            }

            Delta("text_delta", "text", text);
        }

        public void Call(string id, string name) => Open(id, json =>
        {
            json.WriteString("type", "tool_use");
            json.WriteString("id", id);
            json.WriteString("name", name);
            json.WriteStartObject("input");
            json.WriteEndObject();
        });

        public void Arguments(string id, string delta)
        {
            Require(string.Equals(_open, id, StringComparison.Ordinal), $"arguments of '{id}' outside its call");
            Delta("input_json_delta", "partial_json", delta);
        }

        public void End(string id)
        {
            Require(string.Equals(_open, id, StringComparison.Ordinal), $"the end of '{id}' outside its call");
            Close();
        }

        public string Finish(string stop)
        {
            Close();
            Event(_sse, "message_delta", json =>
            {
                json.WriteString("type", "message_delta");
                json.WriteStartObject("delta");
                json.WriteString("stop_reason", stop);
                json.WriteNull("stop_sequence");
                json.WriteEndObject();
                json.WriteStartObject("usage");
                json.WriteNumber("output_tokens", _output);
                json.WriteEndObject();
            });
            Event(_sse, "message_stop", static json => json.WriteString("type", "message_stop"));
            return _sse.ToString();
        }

        private void Open(string block, Action<Utf8JsonWriter> content)
        {
            Close();
            _index++;
            _open = block;
            int at = _index;
            Event(_sse, "content_block_start", json =>
            {
                json.WriteString("type", "content_block_start");
                json.WriteNumber("index", at);
                json.WriteStartObject("content_block");
                content(json);
                json.WriteEndObject();
            });
        }

        private void Delta(string type, string field, string value)
        {
            int at = _index;
            Event(_sse, "content_block_delta", json =>
            {
                json.WriteString("type", "content_block_delta");
                json.WriteNumber("index", at);
                json.WriteStartObject("delta");
                json.WriteString("type", type);
                json.WriteString(field, value);
                json.WriteEndObject();
            });
        }

        private void Close()
        {
            if (_open is not null)
            {
                int closed = _index;
                Event(_sse, "content_block_stop", json =>
                {
                    json.WriteString("type", "content_block_stop");
                    json.WriteNumber("index", closed);
                });
                _open = null;
            }
        }
    }
}
