using System.Buffers;
using System.Text.Json;
using Ag1.Domain.Errors;

namespace Ag1.Mcp.Wire;

/// <summary>
/// Writes the client's messages, each one line ending in <c>\n</c>, with <c>jsonrpc</c> first, then <c>id</c>, <c>method</c>
/// and <c>params</c> (plan revision 104, design notes C3). Parameters are JSON the caller made; they pass the same
/// checks as a server's message before they are written.
/// </summary>
public static class McpWriter
{
    /// <summary>A request, with <paramref name="parameters"/> as its <c>params</c> object, or none when empty.</summary>
    /// <exception cref="McpException">The parameters are not one JSON object within contract 1's limits.</exception>
    public static byte[] Request(McpId id, string method, ReadOnlySpan<byte> parameters) => Write(id, method, parameters);

    /// <summary>A notification, with <paramref name="parameters"/> as its <c>params</c> object, or none when empty.</summary>
    /// <exception cref="McpException">The parameters are not one JSON object within contract 1's limits.</exception>
    public static byte[] Notification(string method, ReadOnlySpan<byte> parameters) => Write(null, method, parameters);

    /// <summary>The answer to any request a server makes: error <c>-32601</c>, with the request's own id.</summary>
    public static byte[] MethodNotFound(McpId id)
    {
        var buffer = new ArrayBufferWriter<byte>();
        using (var writer = new Utf8JsonWriter(buffer))
        {
            writer.WriteStartObject();
            writer.WriteString("jsonrpc", McpProtocol.JsonRpcVersion);
            writer.WritePropertyName("id");
            id.WriteTo(writer);
            writer.WriteStartObject("error");
            writer.WriteNumber("code", McpProtocol.MethodNotFound);
            writer.WriteString("message", "Method not found");
            writer.WriteEndObject();
            writer.WriteEndObject();
        }

        return Line(buffer);
    }

    private static byte[] Write(McpId? id, string method, ReadOnlySpan<byte> parameters)
    {
        ArgumentException.ThrowIfNullOrEmpty(method);
        if (!parameters.IsEmpty)
        {
            McpJsonScan.Check(parameters);
        }

        var buffer = new ArrayBufferWriter<byte>();
        using (var writer = new Utf8JsonWriter(buffer))
        {
            writer.WriteStartObject();
            writer.WriteString("jsonrpc", McpProtocol.JsonRpcVersion);
            if (id is { } value)
            {
                writer.WritePropertyName("id");
                value.WriteTo(writer);
            }

            writer.WriteString("method", method);
            if (!parameters.IsEmpty)
            {
                writer.WritePropertyName("params");
                writer.WriteRawValue(parameters, skipInputValidation: true);
            }

            writer.WriteEndObject();
        }

        return Line(buffer);
    }

    private static byte[] Line(ArrayBufferWriter<byte> buffer)
    {
        if (buffer.WrittenCount > McpLimits.MaxMessageBytes)
        {
            throw new McpException(ErrorCodes.McpMessageTooLarge, "The MCP message to send is larger than 1 MiB.");
        }

        byte[] line = new byte[buffer.WrittenCount + 1];
        buffer.WrittenSpan.CopyTo(line);
        line[^1] = (byte)'\n';
        return line;
    }
}
