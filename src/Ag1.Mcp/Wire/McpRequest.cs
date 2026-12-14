using System.Text.Json;

namespace Ag1.Mcp.Wire;

/// <summary>A request: a method with an id that a response must answer.</summary>
/// <param name="Id">The request's id.</param>
/// <param name="Method">The method.</param>
/// <param name="Params">The parameters, detached from the message, or null.</param>
public sealed record McpRequest(McpId Id, string Method, JsonElement? Params) : McpMessage;
