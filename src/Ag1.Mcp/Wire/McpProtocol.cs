namespace Ag1.Mcp.Wire;

/// <summary>
/// The fixed words of the MCP protocol revisions AG1 Sharp speaks (P7.2, P7.4 contract 1; audit 2026-12-02 T4). The client offers
/// <see cref="Revision"/>, the newest it implements, and accepts the revisions a client of tools alone speaks without a change of
/// behaviour: <see cref="StdioRevisions"/> over stdio, <see cref="HttpRevisions"/> over HTTP. What it read to decide is the
/// specification's own changelogs of 2025-03-26, 2025-06-18 and 2025-11-25 at modelcontextprotocol.io: their changes are to
/// authorization, sampling, elicitation, tasks, icons, titles, structured output and content kinds, none of which a client that
/// sends <c>initialize</c>, <c>tools/list</c>, <c>tools/call</c>, <c>ping</c> and <c>notifications/cancelled</c> uses or must
/// answer; the stdio framing is the same in all four. 2024-11-05 reaches HTTP servers over the older HTTP+SSE transport, which
/// this client does not implement, so it is accepted over stdio only.
/// </summary>
public static class McpProtocol
{
    /// <summary>The revision offered in <c>initialize</c>: the newest the client implements.</summary>
    public const string Revision = "2025-11-25";

    /// <summary>The JSON-RPC version every message names.</summary>
    public const string JsonRpcVersion = "2.0";

    /// <summary>The JSON-RPC error a server's request is answered with: nothing the server asks of the client is offered.</summary>
    public const int MethodNotFound = -32601;

    /// <summary>The client's name in <c>initialize</c>.</summary>
    public const string ClientName = "ag1s";

    /// <summary>The handshake's request.</summary>
    public const string Initialize = "initialize";

    /// <summary>The notification that ends the handshake.</summary>
    public const string Initialized = "notifications/initialized";

    /// <summary>A page of the server's tools.</summary>
    public const string ToolsList = "tools/list";

    /// <summary>A call of one tool.</summary>
    public const string ToolsCall = "tools/call";

    /// <summary>A liveness check.</summary>
    public const string Ping = "ping";

    /// <summary>A cancellation, in either direction.</summary>
    public const string Cancelled = "notifications/cancelled";

    /// <summary>A request's progress, which keeps the call's idle limit from passing (audit 2026-12-02 T10).</summary>
    public const string Progress = "notifications/progress";

    /// <summary>The server's tools changed: the catalog is listed again before the next call (audit 2026-12-02 T3).</summary>
    public const string ToolsListChanged = "notifications/tools/list_changed";

    /// <summary>The revisions accepted from a server over stdio, newest first.</summary>
    public static IReadOnlyList<string> StdioRevisions { get; } = [Revision, "2025-06-18", "2025-03-26", "2024-11-05"];

    /// <summary>The revisions accepted from a server over Streamable HTTP, newest first: those that define that transport.</summary>
    public static IReadOnlyList<string> HttpRevisions { get; } = [Revision, "2025-06-18", "2025-03-26"];
}
