using System.Text;
using System.Text.Json;
using Ag1.Testing.Providers;

namespace Ag1.Host.Tests.Mcp;

/// <summary>
/// A Streamable HTTP MCP server for the loopback fixture (plan revision 113, design notes C12): it answers the
/// handshake, <c>tools/list</c> with one tool <c>echo</c> whose description a test may change, and <c>tools/call</c> with the arguments
/// it was given, each as JSON; a notification is accepted with 202. Its handshake gives the session id <c>sess-1</c>, and a
/// <c>DELETE</c> ends it with 204; it can end a session itself with 404 (audit 2026-12-02 T13).
/// </summary>
internal sealed class McpHttpServer
{
    /// <summary>The description <c>echo</c> is listed with.</summary>
    public string Description { get; set; } = "Returns its text.";

    /// <summary>The status every answer has instead, or null to answer as a server does.</summary>
    public int? Status { get; set; }

    /// <summary>Whether the next request that names a session is answered 404, the session ended; each handshake opens the next.</summary>
    public bool EndSession { get; set; }

    private int _sessions;

    /// <summary>The answer to one request.</summary>
    public FixtureAnswer Answer(FixtureRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (Status is { } status)
        {
            return FixtureAnswer.Text(status, "{}", new KeyValuePair<string, string>("Content-Type", "application/json"));
        }

        if (string.Equals(request.Method, "DELETE", StringComparison.Ordinal))
        {
            return FixtureAnswer.Text(204, string.Empty);
        }

        if (EndSession && request.Header("Mcp-Session-Id") is not null)
        {
            EndSession = false;
            return FixtureAnswer.Text(404, string.Empty);
        }

        using JsonDocument message = JsonDocument.Parse(request.Body);
        JsonElement root = message.RootElement;
        if (!root.TryGetProperty("id", out JsonElement id))
        {
            return FixtureAnswer.Text(202, string.Empty);
        }

        string result = root.GetProperty("method").GetString() switch
        {
            "initialize" => """{"protocolVersion":"2025-11-25","capabilities":{"tools":{}},"serverInfo":{"name":"http-fixture","version":"1"}}""",
            "tools/list" => "{\"tools\":[{\"name\":\"echo\",\"description\":" + Quote(Description) + ",\"inputSchema\":{\"type\":\"object\"}}]}",
            "tools/call" => "{\"content\":[{\"type\":\"text\",\"text\":" + Quote("echo: " + root.GetProperty("params").GetProperty("arguments").GetRawText()) + "}]}",
            _ => "{}",
        };
        string body = "{\"jsonrpc\":\"2.0\",\"id\":" + id.GetRawText() + ",\"result\":" + result + "}";
        return string.Equals(root.GetProperty("method").GetString(), "initialize", StringComparison.Ordinal)
            ? FixtureAnswer.Text(200, body, new KeyValuePair<string, string>("Content-Type", "application/json"), new KeyValuePair<string, string>("Mcp-Session-Id", "sess-" + Interlocked.Increment(ref _sessions).ToString(System.Globalization.CultureInfo.InvariantCulture)))
            : FixtureAnswer.Text(200, body, new KeyValuePair<string, string>("Content-Type", "application/json"));
    }

    private static string Quote(string text) => "\"" + JsonEncodedText.Encode(text, System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping) + "\"";

    /// <summary>The JSON-RPC methods of <paramref name="requests"/>, in order.</summary>
    public static IReadOnlyList<string> Methods(IEnumerable<FixtureRequest> requests) =>
        [.. requests.Where(static request => string.Equals(request.Method, "POST", StringComparison.Ordinal)).Select(static request =>
        {
            using JsonDocument message = JsonDocument.Parse(request.Body);
            return message.RootElement.GetProperty("method").GetString()!;
        })];

    /// <summary>The body of <paramref name="request"/> as text.</summary>
    public static string Body(FixtureRequest request) => Encoding.UTF8.GetString(request.Body.Span);
}
