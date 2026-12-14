using System.Text.Json;
using Ag1.Domain.Errors;

namespace Ag1.Mcp.Wire;

/// <summary>
/// One JSON-RPC 2.0 message of MCP (P7.4 contract 1; plan revision 104, design notes C3): a request, a
/// notification or a response. Every value it holds is detached from the bytes it was read from.
/// </summary>
public abstract record McpMessage
{
    /// <summary>
    /// Reads one message: <see cref="McpJsonScan"/>'s checks first, then <c>jsonrpc</c> as <c>"2.0"</c>, then the shape. A
    /// request has <c>method</c> and <c>id</c>; a notification <c>method</c> without <c>id</c>; a response <c>id</c> with
    /// exactly one of <c>result</c> and <c>error</c>, and no <c>method</c>.
    /// </summary>
    /// <exception cref="McpException">The message breaks a rule of contract 1.</exception>
    public static McpMessage Parse(ReadOnlyMemory<byte> utf8Json)
    {
        McpJsonScan.Check(utf8Json.Span);
        using JsonDocument document = JsonDocument.Parse(utf8Json, new JsonDocumentOptions { MaxDepth = McpLimits.MaxDepth + 1 });
        JsonElement root = document.RootElement;
        if (!root.TryGetProperty("jsonrpc", out JsonElement version) || version.ValueKind != JsonValueKind.String || !version.ValueEquals(McpProtocol.JsonRpcVersion))
        {
            throw Malformed("its jsonrpc member is not \"2.0\"");
        }

        bool hasMethod = root.TryGetProperty("method", out JsonElement method);
        bool hasId = root.TryGetProperty("id", out JsonElement id);
        if (hasMethod)
        {
            string name = method.ValueKind == JsonValueKind.String && method.GetString() is { Length: > 0 } text ? text : throw Malformed("its method is not a name");
            JsonElement? parameters = Params(root);
            return hasId ? new McpRequest(McpId.Read(id), name, parameters) : new McpNotification(name, parameters);
        }

        if (!hasId)
        {
            throw Malformed("it is neither a request, a notification nor a response");
        }

        bool hasResult = root.TryGetProperty("result", out JsonElement result);
        bool hasError = root.TryGetProperty("error", out JsonElement error);
        return (hasResult, hasError) switch
        {
            (true, false) => new McpResponse(McpId.Read(id), result.Clone(), null),
            (false, true) => new McpResponse(McpId.Read(id), null, Error(error)),
            _ => throw Malformed("a response must hold exactly one of result and error"),
        };
    }

    private static JsonElement? Params(JsonElement root)
    {
        if (!root.TryGetProperty("params", out JsonElement parameters))
        {
            return null;
        }

        return parameters.ValueKind is JsonValueKind.Object or JsonValueKind.Array ? parameters.Clone() : throw Malformed("its params are neither an object nor an array");
    }

    private static McpError Error(JsonElement error)
    {
        if (error.ValueKind != JsonValueKind.Object
            || !error.TryGetProperty("code", out JsonElement code) || code.ValueKind != JsonValueKind.Number || !code.TryGetInt64(out long number)
            || !error.TryGetProperty("message", out JsonElement message) || message.ValueKind != JsonValueKind.String)
        {
            throw Malformed("its error is not {code, message}");
        }

        return new McpError(number, message.GetString()!, error.TryGetProperty("data", out JsonElement data) ? data.Clone() : null);
    }

    private static McpException Malformed(string why) => new(ErrorCodes.McpMalformed, "The MCP message is malformed: " + why + ".");
}
