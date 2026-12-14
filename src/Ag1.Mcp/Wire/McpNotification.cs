using System.Text.Json;

namespace Ag1.Mcp.Wire;

/// <summary>A notification: a method without an id, which nothing answers.</summary>
/// <param name="Method">The method.</param>
/// <param name="Params">The parameters, detached from the message, or null.</param>
public sealed record McpNotification(string Method, JsonElement? Params) : McpMessage;
