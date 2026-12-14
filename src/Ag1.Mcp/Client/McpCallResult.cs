using System.Text.Json;
using Ag1.Mcp.Wire;

namespace Ag1.Mcp.Client;

/// <summary>
/// What a tool call answered: its result whole, whether the server called it an error, and the response's bytes; or the JSON-RPC
/// error it answered with instead (audit 2026-12-02 T10), which is the server's answer too and is shown to the model as its words.
/// </summary>
/// <param name="Result">The call's result, an object with a <c>content</c> array, detached from the response; undefined for an error.</param>
/// <param name="IsError">The result's <c>isError</c>, or true for a JSON-RPC error; false when it gave none.</param>
/// <param name="Response">The response's bytes as the server sent them, for the artifact (P7.4 contract 5).</param>
/// <param name="Error">The JSON-RPC error the server answered with, or null for a result.</param>
public sealed record McpCallResult(JsonElement Result, bool IsError, ReadOnlyMemory<byte> Response, McpError? Error = null);
