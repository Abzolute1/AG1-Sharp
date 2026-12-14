using System.Text.Json;

namespace Ag1.Mcp.Wire;

/// <summary>A response to a request: its id, with exactly one of a result and an error.</summary>
/// <param name="Id">The id of the request it answers.</param>
/// <param name="Result">The result, detached from the message, when the request succeeded.</param>
/// <param name="Error">The error, when it failed.</param>
public sealed record McpResponse(McpId Id, JsonElement? Result, McpError? Error) : McpMessage;
