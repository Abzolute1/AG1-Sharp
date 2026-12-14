using System.Buffers;
using System.Globalization;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using Ag1.Testing.Providers;

namespace Ag1.Host.Tests.LiveSmoke;

/// <summary>
/// Messages API streams for the extended run's offline model, shaped as <see cref="LiveFixtures"/> shapes them: a thinking block
/// (unless the reply has none), then text or any number of tool calls in one message, and the usage with
/// <c>output_tokens_details.thinking_tokens</c> as the live API reported it in the first run.
/// </summary>
internal static class ScriptedAnswers
{
    private static readonly JsonWriterOptions Writing = new() { Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping };

    /// <summary>One answer.</summary>
    /// <param name="number">The answer's number, for its ids.</param>
    /// <param name="reply">What it says or calls.</param>
    /// <param name="counts">Its usage: input, cache write, cache read.</param>
    public static FixtureAnswer Of(int number, ScriptedReply reply, (long Input, long Creation, long Read) counts)
    {
        ArgumentNullException.ThrowIfNull(reply);
        var body = new StringBuilder(Start(number, counts));
        int index = 0;
        if (reply.Think)
        {
            body.Append(Block(index, "thinking", writer =>
            {
                writer.WriteString("thinking", string.Empty);
                writer.WriteString("signature", string.Empty);
            }));
            body.Append(Delta(index, "thinking_delta", "thinking", "Working out step " + number.ToString(CultureInfo.InvariantCulture) + "."));
            body.Append(Delta(index, "signature_delta", "signature", "sig-scripted-" + number.ToString(CultureInfo.InvariantCulture)));
            body.Append(Stop(index++));
        }

        if (reply.Calls.Count == 0)
        {
            body.Append(Block(index, "text", writer => writer.WriteString("text", string.Empty)));
            body.Append(Delta(index, "text_delta", "text", reply.Text));
            body.Append(Stop(index));
        }

        foreach ((string tool, string arguments) in reply.Calls)
        {
            string id = "toolu_" + number.ToString(CultureInfo.InvariantCulture) + "_" + index.ToString(CultureInfo.InvariantCulture);
            body.Append(Block(index, "tool_use", writer =>
            {
                writer.WriteString("id", id);
                writer.WriteString("name", tool);
                writer.WriteStartObject("input");
                writer.WriteEndObject();
            }));
            body.Append(Delta(index, "input_json_delta", "partial_json", arguments));
            body.Append(Stop(index++));
        }

        body.Append(Event("message_delta", writer =>
        {
            writer.WriteString("type", "message_delta");
            writer.WriteStartObject("delta");
            writer.WriteString("stop_reason", reply.Calls.Count == 0 ? "end_turn" : "tool_use");
            writer.WriteNull("stop_sequence");
            writer.WriteEndObject();
            writer.WriteStartObject("usage");
            writer.WriteNumber("output_tokens", 60);
            writer.WriteStartObject("output_tokens_details");
            writer.WriteNumber("thinking_tokens", reply.Think ? 20 : 0);
            writer.WriteEndObject();
            writer.WriteEndObject();
        }));
        body.Append(Event("message_stop", writer => writer.WriteString("type", "message_stop")));
        return new FixtureAnswer(200, "OK", [new("Content-Type", "text/event-stream"), new("request-id", LiveFixtures.RequestId(number))], [Encoding.UTF8.GetBytes(body.ToString())]);
    }

    private static string Start(int number, (long Input, long Creation, long Read) counts) => Event("message_start", writer =>
    {
        writer.WriteString("type", "message_start");
        writer.WriteStartObject("message");
        writer.WriteString("id", "msg_scripted_" + number.ToString(CultureInfo.InvariantCulture));
        writer.WriteString("type", "message");
        writer.WriteString("role", "assistant");
        writer.WriteString("model", LiveFixtures.Model);
        writer.WriteStartArray("content");
        writer.WriteEndArray();
        writer.WriteNull("stop_reason");
        writer.WriteNull("stop_sequence");
        writer.WriteStartObject("usage");
        writer.WriteNumber("input_tokens", counts.Input);
        writer.WriteNumber("cache_creation_input_tokens", counts.Creation);
        writer.WriteNumber("cache_read_input_tokens", counts.Read);
        writer.WriteNumber("output_tokens", 1);
        writer.WriteEndObject();
        writer.WriteStartArray("input_transformations");
        writer.WriteEndArray();
        writer.WriteEndObject();
    });

    private static string Block(int index, string type, Action<Utf8JsonWriter> fields) => Event("content_block_start", writer =>
    {
        writer.WriteString("type", "content_block_start");
        writer.WriteNumber("index", index);
        writer.WriteStartObject("content_block");
        writer.WriteString("type", type);
        fields(writer);
        writer.WriteEndObject();
    });

    private static string Delta(int index, string type, string member, string value) => Event("content_block_delta", writer =>
    {
        writer.WriteString("type", "content_block_delta");
        writer.WriteNumber("index", index);
        writer.WriteStartObject("delta");
        writer.WriteString("type", type);
        writer.WriteString(member, value);
        writer.WriteEndObject();
    });

    private static string Stop(int index) => Event("content_block_stop", writer =>
    {
        writer.WriteString("type", "content_block_stop");
        writer.WriteNumber("index", index);
    });

    private static string Event(string name, Action<Utf8JsonWriter> write)
    {
        var buffer = new ArrayBufferWriter<byte>();
        using (var writer = new Utf8JsonWriter(buffer, Writing))
        {
            writer.WriteStartObject();
            write(writer);
            writer.WriteEndObject();
        }

        return "event: " + name + "\ndata: " + Encoding.UTF8.GetString(buffer.WrittenSpan) + "\n\n";
    }
}
