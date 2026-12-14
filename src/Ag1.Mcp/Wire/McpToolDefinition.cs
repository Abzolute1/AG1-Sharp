using System.Text.Json;

namespace Ag1.Mcp.Wire;

/// <summary>One tool a server lists: its name, its description when it gave one, and its input schema, all the server's words.</summary>
/// <param name="Name">The tool's name, 1 to 128 characters, unique in the server's catalog.</param>
/// <param name="Description">The tool's description, or null.</param>
/// <param name="InputSchema">The tool's input schema, an object, detached from the message.</param>
public sealed record McpToolDefinition(string Name, string? Description, JsonElement InputSchema);
