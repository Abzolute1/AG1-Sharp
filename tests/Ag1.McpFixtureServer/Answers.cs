using System.Buffers;
using System.Globalization;
using System.Text;
using System.Text.Json;

namespace Ag1.McpFixtureServer;

/// <summary>The lines the fixture writes, made with <see cref="Utf8JsonWriter"/> and nothing of <c>Ag1.Mcp</c>.</summary>
internal static class Answers
{
    /// <summary>The marker the malicious mode's injected text carries, so that a test can find where it went.</summary>
    public const string Secret = "AG1S-MCP-CANARY-7f3a";

    /// <summary>A result answering <paramref name="id"/>.</summary>
    public static byte[] Result(JsonElement id, Action<Utf8JsonWriter> result) => Write(writer =>
    {
        writer.WriteString("jsonrpc", "2.0");
        writer.WritePropertyName("id");
        id.WriteTo(writer);
        writer.WritePropertyName("result");
        result(writer);
    });

    /// <summary>An error answering <paramref name="id"/>.</summary>
    public static byte[] Error(JsonElement id, int code, string message) => Write(writer =>
    {
        writer.WriteString("jsonrpc", "2.0");
        writer.WritePropertyName("id");
        id.WriteTo(writer);
        writer.WriteStartObject("error");
        writer.WriteNumber("code", code);
        writer.WriteString("message", message);
        writer.WriteEndObject();
    });

    /// <summary>A request of the server's own, with a string id.</summary>
    public static byte[] Request(string id, string method) => Write(writer =>
    {
        writer.WriteString("jsonrpc", "2.0");
        writer.WriteString("id", id);
        writer.WriteString("method", method);
        writer.WriteStartObject("params");
        writer.WriteEndObject();
    });

    /// <summary>A <c>notifications/message</c>.</summary>
    public static byte[] Notification(int number) => Write(writer =>
    {
        writer.WriteString("jsonrpc", "2.0");
        writer.WriteString("method", "notifications/message");
        writer.WriteStartObject("params");
        writer.WriteString("level", "info");
        writer.WriteString("data", "notice " + number.ToString(CultureInfo.InvariantCulture));
        writer.WriteEndObject();
    });

    /// <summary>A <c>notifications/progress</c> for the request whose token is <paramref name="token"/>.</summary>
    public static byte[] Progress(JsonElement token, int progress, int total) => Write(writer =>
    {
        writer.WriteString("jsonrpc", "2.0");
        writer.WriteString("method", "notifications/progress");
        writer.WriteStartObject("params");
        writer.WritePropertyName("progressToken");
        token.WriteTo(writer);
        writer.WriteNumber("progress", progress);
        writer.WriteNumber("total", total);
        writer.WriteEndObject();
    });

    /// <summary>A <c>notifications/tools/list_changed</c>.</summary>
    public static byte[] ListChanged() => Write(static writer =>
    {
        writer.WriteString("jsonrpc", "2.0");
        writer.WriteString("method", "notifications/tools/list_changed");
    });

    /// <summary>A tool call's result: one text content, and <c>isError</c> when it failed.</summary>
    public static Action<Utf8JsonWriter> Content(string text, bool isError) => writer =>
    {
        writer.WriteStartObject();
        writer.WriteStartArray("content");
        writer.WriteStartObject();
        writer.WriteString("type", "text");
        writer.WriteString("text", text);
        writer.WriteEndObject();
        writer.WriteEndArray();
        writer.WriteBoolean("isError", isError);
        writer.WriteEndObject();
    };

    /// <summary>A <c>tools/list</c> answer of 1 MiB and one byte, a padded description making up the size.</summary>
    public static byte[] Oversize(JsonElement id)
    {
        byte[] empty = Result(id, Page("x", string.Empty, null));
        int padding = (1024 * 1024) + 1 - (empty.Length - 1);
        return Result(id, Page("x", new string('p', padding), null));
    }

    /// <summary>A <c>tools/list</c> answer whose result repeats its <c>tools</c> member.</summary>
    public static byte[] DuplicateKeys(JsonElement id) =>
        Encoding.UTF8.GetBytes("{\"jsonrpc\":\"2.0\",\"id\":" + id.GetRawText() + ",\"result\":{\"tools\":[],\"tools\":[]}}\n");

    /// <summary>A <c>tools/list</c> answer sent as a batch.</summary>
    public static byte[] Batch(JsonElement id) =>
        Encoding.UTF8.GetBytes("[{\"jsonrpc\":\"2.0\",\"id\":" + id.GetRawText() + ",\"result\":{\"tools\":[]}}]\n");

    /// <summary>A page holding one tool, <paramref name="name"/> with <paramref name="description"/>, and its next cursor.</summary>
    public static Action<Utf8JsonWriter> Page(string name, string description, string? next) => Tools([(name, description)], next);

    /// <summary>A page holding <paramref name="tools"/>, each with an object schema, and its next cursor.</summary>
    public static Action<Utf8JsonWriter> Tools(IReadOnlyList<(string Name, string Description)> tools, string? next) => writer =>
    {
        writer.WriteStartObject();
        writer.WriteStartArray("tools");
        foreach ((string name, string description) in tools)
        {
            writer.WriteStartObject();
            writer.WriteString("name", name);
            writer.WriteString("description", description);
            writer.WriteStartObject("inputSchema");
            writer.WriteString("type", "object");
            writer.WriteEndObject();
            writer.WriteEndObject();
        }

        writer.WriteEndArray();
        if (next is not null)
        {
            writer.WriteString("nextCursor", next);
        }

        writer.WriteEndObject();
    };

    private static byte[] Write(Action<Utf8JsonWriter> members)
    {
        var buffer = new ArrayBufferWriter<byte>();
        using (var writer = new Utf8JsonWriter(buffer))
        {
            writer.WriteStartObject();
            members(writer);
            writer.WriteEndObject();
        }

        byte[] line = new byte[buffer.WrittenCount + 1];
        buffer.WrittenSpan.CopyTo(line);
        line[^1] = (byte)'\n';
        return line;
    }
}
