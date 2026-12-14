using System.Globalization;
using System.Text;
using System.Text.Json;
using Ag1.Contracts.Model;
using Ag1.Domain.Ports;
using Ag1.Domain.Providers;
using Ag1.Providers.Anthropic;
using Ag1.Providers.Gemini;
using Ag1.Providers.OpenAi;
using Ag1.Providers.OpenAiResponses;
using Ag1.Testing.Providers;
using Microsoft.Extensions.Time.Testing;

namespace Ag1.Kernel.Tests.Drafts;

/// <summary>
/// One long <c>write</c> call as each of the four wires streams it (D-P8-65), in the shapes of the providers' own stream tests: the
/// arguments in pieces of the size given (Anthropic, OpenAI-compatible, Responses), or whole in one chunk (Gemini); and the events the
/// real adapter gives for those bytes, read over an egress in memory, however much of them arrives.
/// </summary>
internal static class DraftWires
{
    /// <summary>The path the call writes.</summary>
    public const string Path = "src/game/main.js";

    /// <summary>The wires, by the names the tests use.</summary>
    public static readonly string[] Names = ["anthropic", "openai", "responses", "gemini"];

    private static readonly ModelRequest Request = new("s", [new UserMessage("tail")], [], 100, ModelEffort.None);

    private static readonly ProviderProfile Responses =
        new("openai", ProviderProtocol.OpenAiResponses, new Uri("https://api.openai.com/v1"), "gpt-6.2-astra", 400_000, 128_000, SecretRef: "openai");

    private static readonly ProviderProfile Gemini =
        new("gemini", ProviderProtocol.Gemini, new Uri("https://generativelanguage.googleapis.com/v1beta"), "gemini-3-pro-preview", 1_048_576, 65_536, SecretRef: "gemini");

    /// <summary>The call's arguments: the path first, then a file of 80 lines.</summary>
    public static string Arguments { get; } = MakeArguments();

    /// <summary>The bytes <paramref name="wire"/> sends for the call, its arguments in pieces of <paramref name="piece"/> characters.</summary>
    public static byte[] Body(string wire, int piece) => Encoding.UTF8.GetBytes(wire switch
    {
        "anthropic" => Anthropic(Pieces(piece)),
        "openai" => OpenAiCompat(Pieces(piece)),
        "responses" => ResponsesStream(Pieces(piece)),
        "gemini" => GeminiStream(),
        _ => throw new ArgumentOutOfRangeException(nameof(wire), wire, "not a wire"),
    });

    /// <summary>The events the real adapter of <paramref name="wire"/> gives for <paramref name="body"/>, the digest of the request left aside.</summary>
    public static async Task<List<ModelEvent>> EventsAsync(string wire, byte[] body, CancellationToken cancellationToken)
    {
        ScriptedEgress egress = ScriptedEgress.Serving(body, static () => 17);
        (IModelProvider<ModelRequest, ModelEvent> provider, ProviderProfile profile) = wire switch
        {
            "anthropic" => ((IModelProvider<ModelRequest, ModelEvent>)new AnthropicProvider(egress, new FakeTimeProvider()), ProviderProfile.AnthropicDefault),
            "openai" => (new OpenAiCompatProvider(egress, new FakeTimeProvider()), ProviderProfile.LocalDefault),
            "responses" => (new ResponsesProvider(egress, new FakeTimeProvider()), Responses),
            _ => (new GeminiProvider(egress, new FakeTimeProvider(), new ZeroRandom()), Gemini),
        };

        var events = new List<ModelEvent>();
        await foreach (ModelEvent one in provider.StreamAsync(Request, profile, cancellationToken))
        {
            if (one is not RequestSent)
            {
                events.Add(one);
            }
        }

        return events;
    }

    private static string MakeArguments()
    {
        var content = new StringBuilder();
        for (int line = 1; line <= 80; line++)
        {
            content.Append(CultureInfo.InvariantCulture, $"const row{line} = draw(frame, {line});\n");
        }

        return "{\"path\":\"" + Path + "\",\"content\":\"" + JsonEncodedText.Encode(content.ToString()) + "\"}";
    }

    private static List<string> Pieces(int piece)
    {
        var pieces = new List<string>();
        for (int at = 0; at < Arguments.Length; at += piece)
        {
            pieces.Add(Arguments.Substring(at, Math.Min(piece, Arguments.Length - at)));
        }

        return pieces;
    }

    private static string Escaped(string text) => JsonEncodedText.Encode(text).ToString();

    private static string Anthropic(List<string> pieces)
    {
        var body = new StringBuilder();
        Event(body, "message_start", """{"type":"message_start","message":{"id":"msg_01","type":"message","role":"assistant","model":"claude-opus-5-5","content":[],"stop_reason":null,"stop_sequence":null,"usage":{"input_tokens":25,"output_tokens":1}}}""");
        Event(body, "content_block_start", """{"type":"content_block_start","index":0,"content_block":{"type":"tool_use","id":"toolu_01","name":"write","input":{}}}""");
        foreach (string piece in pieces)
        {
            Event(body, "content_block_delta", "{\"type\":\"content_block_delta\",\"index\":0,\"delta\":{\"type\":\"input_json_delta\",\"partial_json\":\"" + Escaped(piece) + "\"}}");
        }

        Event(body, "content_block_stop", """{"type":"content_block_stop","index":0}""");
        Event(body, "message_delta", """{"type":"message_delta","delta":{"stop_reason":"tool_use","stop_sequence":null},"usage":{"output_tokens":900}}""");
        Event(body, "message_stop", """{"type":"message_stop"}""");
        return body.ToString();
    }

    private static string OpenAiCompat(List<string> pieces)
    {
        const string Head = "{\"id\":\"chatcmpl-1\",\"object\":\"chat.completion.chunk\",\"created\":1763600000,\"model\":\"qwen3.6-35b-a3b\",\"choices\":[{\"index\":0,\"delta\":";
        var body = new StringBuilder();
        Data(body, Head + """{"role":"assistant","tool_calls":[{"index":0,"id":"call_1","type":"function","function":{"name":"write","arguments":""}}]},"finish_reason":null}]}""");
        foreach (string piece in pieces)
        {
            Data(body, Head + "{\"tool_calls\":[{\"index\":0,\"function\":{\"arguments\":\"" + Escaped(piece) + "\"}}]},\"finish_reason\":null}]}");
        }

        Data(body, Head + """{},"finish_reason":"tool_calls"}]}""");
        Data(body, "[DONE]");
        return body.ToString();
    }

    private static string ResponsesStream(List<string> pieces)
    {
        var body = new StringBuilder();
        Event(body, "response.created", """{"type":"response.created","response":{"id":"resp_1","object":"response","status":"in_progress","output":[],"usage":null},"sequence_number":0}""");
        Event(body, "response.output_item.added", """{"type":"response.output_item.added","output_index":0,"item":{"id":"fc_1","type":"function_call","status":"in_progress","arguments":"","call_id":"call_1","name":"write"},"sequence_number":1}""");
        int sequence = 2;
        foreach (string piece in pieces)
        {
            Event(body, "response.function_call_arguments.delta", "{\"type\":\"response.function_call_arguments.delta\",\"item_id\":\"fc_1\",\"output_index\":0,\"delta\":\"" + Escaped(piece) + "\",\"sequence_number\":" + sequence++.ToString(CultureInfo.InvariantCulture) + "}");
        }

        string whole = Escaped(Arguments);
        Event(body, "response.function_call_arguments.done", "{\"type\":\"response.function_call_arguments.done\",\"item_id\":\"fc_1\",\"output_index\":0,\"arguments\":\"" + whole + "\",\"sequence_number\":" + sequence++.ToString(CultureInfo.InvariantCulture) + "}");
        Event(body, "response.output_item.done", "{\"type\":\"response.output_item.done\",\"output_index\":0,\"item\":{\"id\":\"fc_1\",\"type\":\"function_call\",\"status\":\"completed\",\"arguments\":\"" + whole + "\",\"call_id\":\"call_1\",\"name\":\"write\"},\"sequence_number\":" + sequence++.ToString(CultureInfo.InvariantCulture) + "}");
        Event(body, "response.completed", "{\"type\":\"response.completed\",\"response\":{\"id\":\"resp_1\",\"object\":\"response\",\"status\":\"completed\",\"error\":null,\"incomplete_details\":null,\"store\":false,\"usage\":{\"input_tokens\":12,\"input_tokens_details\":{\"cached_tokens\":0,\"cache_write_tokens\":0},\"output_tokens\":900,\"output_tokens_details\":{\"reasoning_tokens\":0},\"total_tokens\":912}},\"sequence_number\":" + sequence.ToString(CultureInfo.InvariantCulture) + "}");
        return body.ToString();
    }

    private static string GeminiStream() =>
        "data: {\"candidates\":[{\"content\":{\"parts\":[{\"functionCall\":{\"name\":\"write\",\"args\":" + Arguments + "}}],\"role\":\"model\"},\"finishReason\":\"STOP\",\"index\":0}],"
        + "\"usageMetadata\":{\"promptTokenCount\":10,\"candidatesTokenCount\":900,\"totalTokenCount\":910}}\r\n\r\n";

    private static void Event(StringBuilder body, string name, string data) => body.Append("event: ").Append(name).Append('\n').Append("data: ").Append(data).Append("\n\n");

    private static void Data(StringBuilder body, string data) => body.Append("data: ").Append(data).Append("\n\n");

    /// <summary>Randomness that is all zeros, so that the ids Gemini's adapter makes for calls are known.</summary>
    private sealed class ZeroRandom : IRandomSource
    {
        public void Fill(Span<byte> destination) => destination.Clear();
    }
}
