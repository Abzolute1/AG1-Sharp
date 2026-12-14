using System.Buffers;
using System.Globalization;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using Ag1.Testing.Providers;

namespace Ag1.Host.Tests.LiveSmoke;

/// <summary>
/// Hand-written Messages API answers for the live smoke gate's offline run, shaped as the <c>claude-api</c> reference describes a
/// stream of <c>claude-sonnet-5-5</c> with the beta <c>thinking-binding-controls-2026-08-01</c>: <c>message_start</c> with the four
/// usage counts and <c>input_transformations</c>, a signed thinking block, then text or a tool call, <c>message_delta</c> with the
/// stop reason and output tokens, <c>message_stop</c>. Each 200 carries a <c>request-id</c> header.
/// </summary>
internal static class LiveFixtures
{
    /// <summary>The model every answer names.</summary>
    public const string Model = "claude-sonnet-5-5";

    private static readonly JsonWriterOptions Writing = new() { Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping };

    /// <summary>The usage of one answer's <c>message_start</c>.</summary>
    public sealed record Counts(long Input, long CacheCreation, long CacheRead, long Output = 40);

    /// <summary>An answer that thinks, then calls <paramref name="tool"/> with <paramref name="arguments"/>.</summary>
    public static FixtureAnswer Call(int number, string id, string tool, string arguments, Counts counts, string? transformations = "[]") =>
        Stream(number, Start(number, counts, transformations) + Thinking(0, number)
            + Event("content_block_start", writer =>
            {
                Head(writer, "content_block_start", 1);
                writer.WriteStartObject("content_block");
                writer.WriteString("type", "tool_use");
                writer.WriteString("id", id);
                writer.WriteString("name", tool);
                writer.WriteStartObject("input");
                writer.WriteEndObject();
                writer.WriteEndObject();
            })
            + Delta(1, "input_json_delta", "partial_json", arguments) + Stop(1) + End("tool_use", counts.Output));

    /// <summary>An answer that thinks, then says <paramref name="text"/>.</summary>
    public static FixtureAnswer Say(int number, string text, Counts counts, string? transformations = "[]") =>
        Stream(number, Start(number, counts, transformations) + Thinking(0, number) + Text(1, text) + End("end_turn", counts.Output));

    /// <summary>The API's refusal of an invalid request: a 400 whose JSON body names the error and the request.</summary>
    public static FixtureAnswer Invalid(int number, string message) => new(
        400,
        "Bad Request",
        [new("Content-Type", "application/json"), new("request-id", RequestId(number))],
        [Json(writer =>
        {
            writer.WriteString("type", "error");
            writer.WriteStartObject("error");
            writer.WriteString("type", "invalid_request_error");
            writer.WriteString("message", message);
            writer.WriteEndObject();
            writer.WriteString("request_id", RequestId(number));
        })]);

    /// <summary>
    /// An answer whose first chunk carries the start and the first token, and whose rest never comes: the server waits until it is
    /// disposed, so only a cancel on the client's side ends the exchange.
    /// </summary>
    public static FixtureAnswer Hanging(int number, Counts counts) =>
        new FixtureAnswer(200, "OK", Headers(number), [Encoding.UTF8.GetBytes(Start(number, counts, "[]") + Text(0, "1\n")), Encoding.UTF8.GetBytes(End("end_turn", 10))])
        {
            BeforeChunk = static (index, token) => index == 0 ? Task.CompletedTask : new TaskCompletionSource().Task.WaitAsync(token),
        };

    /// <summary>The request id of answer <paramref name="number"/>.</summary>
    public static string RequestId(int number) => "req_offline_" + number.ToString("00", CultureInfo.InvariantCulture);

    private static FixtureAnswer Stream(int number, string body) => new(200, "OK", Headers(number), [Encoding.UTF8.GetBytes(body)]);

    private static KeyValuePair<string, string>[] Headers(int number) => [new("Content-Type", "text/event-stream"), new("request-id", RequestId(number))];

    private static string Start(int number, Counts counts, string? transformations) => Event("message_start", writer =>
    {
        writer.WriteString("type", "message_start");
        writer.WriteStartObject("message");
        writer.WriteString("id", "msg_offline_" + number.ToString(CultureInfo.InvariantCulture));
        writer.WriteString("type", "message");
        writer.WriteString("role", "assistant");
        writer.WriteString("model", Model);
        writer.WriteStartArray("content");
        writer.WriteEndArray();
        writer.WriteNull("stop_reason");
        writer.WriteNull("stop_sequence");
        writer.WriteStartObject("usage");
        writer.WriteNumber("input_tokens", counts.Input);
        writer.WriteNumber("cache_creation_input_tokens", counts.CacheCreation);
        writer.WriteNumber("cache_read_input_tokens", counts.CacheRead);
        writer.WriteStartObject("cache_creation");
        writer.WriteNumber("ephemeral_5m_input_tokens", counts.CacheCreation);
        writer.WriteNumber("ephemeral_1h_input_tokens", 0);
        writer.WriteEndObject();
        writer.WriteNumber("output_tokens", 1);
        writer.WriteEndObject();
        if (transformations is not null)
        {
            writer.WritePropertyName("input_transformations");
            writer.WriteRawValue(transformations);
        }

        writer.WriteEndObject();
    });

    private static string Thinking(int index, int number) =>
        Event("content_block_start", writer =>
        {
            Head(writer, "content_block_start", index);
            writer.WriteStartObject("content_block");
            writer.WriteString("type", "thinking");
            writer.WriteString("thinking", string.Empty);
            writer.WriteString("signature", string.Empty);
            writer.WriteEndObject();
        })
        + Delta(index, "thinking_delta", "thinking", "Planning step " + number.ToString(CultureInfo.InvariantCulture) + ".")
        + Delta(index, "signature_delta", "signature", "sig-offline-" + number.ToString(CultureInfo.InvariantCulture))
        + Stop(index);

    private static string Text(int index, string text) =>
        Event("content_block_start", writer =>
        {
            Head(writer, "content_block_start", index);
            writer.WriteStartObject("content_block");
            writer.WriteString("type", "text");
            writer.WriteString("text", string.Empty);
            writer.WriteEndObject();
        })
        + Delta(index, "text_delta", "text", text) + Stop(index);

    private static string Delta(int index, string type, string member, string value) => Event("content_block_delta", writer =>
    {
        Head(writer, "content_block_delta", index);
        writer.WriteStartObject("delta");
        writer.WriteString("type", type);
        writer.WriteString(member, value);
        writer.WriteEndObject();
    });

    private static string Stop(int index) => Event("content_block_stop", writer => Head(writer, "content_block_stop", index));

    private static string End(string reason, long output) =>
        Event("message_delta", writer =>
        {
            writer.WriteString("type", "message_delta");
            writer.WriteStartObject("delta");
            writer.WriteString("stop_reason", reason);
            writer.WriteNull("stop_sequence");
            writer.WriteEndObject();
            writer.WriteStartObject("usage");
            writer.WriteNumber("output_tokens", output);
            writer.WriteEndObject();
        })
        + Event("message_stop", writer => writer.WriteString("type", "message_stop"));

    private static void Head(Utf8JsonWriter writer, string type, int index)
    {
        writer.WriteString("type", type);
        writer.WriteNumber("index", index);
    }

    private static string Event(string name, Action<Utf8JsonWriter> write) => "event: " + name + "\ndata: " + Encoding.UTF8.GetString(Json(write)) + "\n\n";

    private static byte[] Json(Action<Utf8JsonWriter> write)
    {
        var buffer = new ArrayBufferWriter<byte>();
        using (var writer = new Utf8JsonWriter(buffer, Writing))
        {
            writer.WriteStartObject();
            write(writer);
            writer.WriteEndObject();
        }

        return buffer.WrittenSpan.ToArray();
    }
}
