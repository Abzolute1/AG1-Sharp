using System.Text.Json;

namespace Ag1.Mcp.Wire;

/// <summary>A JSON-RPC error a server answered with: its code, its message, and its data when it gave some.</summary>
/// <param name="Code">The error's code.</param>
/// <param name="Message">The error's message, the server's words, never trusted.</param>
/// <param name="Data">The error's data, detached from the message, or null.</param>
public sealed record McpError(long Code, string Message, JsonElement? Data);
