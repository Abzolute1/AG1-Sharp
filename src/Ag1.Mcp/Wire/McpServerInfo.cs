namespace Ag1.Mcp.Wire;

/// <summary>What a server says of itself in <c>initialize</c>: kept when given as strings, never trusted.</summary>
/// <param name="Name">The server's name for itself, or null.</param>
/// <param name="Version">The server's version, or null.</param>
/// <param name="Revision">The protocol revision negotiated: one of those the client accepts (audit 2026-12-02 T4).</param>
/// <param name="ToolsListChanged">Whether the server said it sends <c>notifications/tools/list_changed</c>.</param>
public sealed record McpServerInfo(string? Name, string? Version, string Revision = McpProtocol.Revision, bool ToolsListChanged = false);
