using System.Buffers;
using System.Text.Json;
using System.Text.RegularExpressions;
using Ag1.Domain.Errors;

namespace Ag1.Mcp.Wire;

/// <summary>
/// The handshake of P7.4 contract 1 (plan revision 104, design notes C3; audit 2026-12-02 T4): <c>initialize</c>
/// offering the newest revision AG1 Sharp speaks and no capability, a result that must name one of the revisions the transport
/// accepts, then <c>notifications/initialized</c>. The revision the server named is the session's.
/// </summary>
public static partial class McpHandshake
{
    /// <summary>The <c>params</c> of <c>initialize</c>, naming the client and its <paramref name="version"/>.</summary>
    public static byte[] InitializeParams(string version)
    {
        ArgumentException.ThrowIfNullOrEmpty(version);
        var buffer = new ArrayBufferWriter<byte>();
        using (var writer = new Utf8JsonWriter(buffer))
        {
            writer.WriteStartObject();
            writer.WriteString("protocolVersion", McpProtocol.Revision);
            writer.WriteStartObject("capabilities");
            writer.WriteEndObject();
            writer.WriteStartObject("clientInfo");
            writer.WriteString("name", McpProtocol.ClientName);
            writer.WriteString("version", version);
            writer.WriteEndObject();
            writer.WriteEndObject();
        }

        return buffer.WrittenSpan.ToArray();
    }

    /// <summary>Reads the result of <c>initialize</c> over stdio, which must name one of <see cref="McpProtocol.StdioRevisions"/>.</summary>
    /// <exception cref="McpException">The result is not an object, or names a revision that is not accepted.</exception>
    public static McpServerInfo ReadInitializeResult(JsonElement result) => ReadInitializeResult(result, McpProtocol.StdioRevisions);

    /// <summary>Reads the result of <c>initialize</c>, which must name one of <paramref name="accepted"/>.</summary>
    /// <exception cref="McpException">The result is not an object, or names a revision that is not accepted.</exception>
    public static McpServerInfo ReadInitializeResult(JsonElement result, IReadOnlyList<string> accepted)
    {
        ArgumentNullException.ThrowIfNull(accepted);
        if (result.ValueKind != JsonValueKind.Object)
        {
            throw new McpException(ErrorCodes.McpMalformed, "The MCP server's initialize result is not an object.");
        }

        string speaks = "AG1 Sharp speaks " + string.Join(", ", accepted) + " on this transport";
        if (!result.TryGetProperty("protocolVersion", out JsonElement revision) || revision.ValueKind != JsonValueKind.String)
        {
            throw new McpException(ErrorCodes.McpRevisionMismatch, "The MCP server named no protocol revision; " + speaks + ".");
        }

        string given = revision.GetString()!;
        if (!accepted.Contains(given, StringComparer.Ordinal))
        {
            // The server's words are named only when they are a revision's shape, so that its text never reaches an error unread.
            string named = RevisionShape().IsMatch(given) ? "revision " + given : "a revision that is not a date";
            throw new McpException(ErrorCodes.McpRevisionMismatch, "The MCP server offered " + named + "; " + speaks + ".");
        }

        bool listChanged = result.TryGetProperty("capabilities", out JsonElement capabilities) && capabilities.ValueKind == JsonValueKind.Object
            && capabilities.TryGetProperty("tools", out JsonElement tools) && tools.ValueKind == JsonValueKind.Object
            && tools.TryGetProperty("listChanged", out JsonElement changed) && changed.ValueKind == JsonValueKind.True;
        return result.TryGetProperty("serverInfo", out JsonElement info) && info.ValueKind == JsonValueKind.Object
            ? new McpServerInfo(Text(info, "name"), Text(info, "version"), given, listChanged)
            : new McpServerInfo(null, null, given, listChanged);
    }

    private static string? Text(JsonElement info, string name) =>
        info.TryGetProperty(name, out JsonElement value) && value.ValueKind == JsonValueKind.String ? value.GetString() : null;

    // \A and \z, not ^ and $: $ also matches before a final newline, which would let "2025-11-25\n" through as a date.
    [GeneratedRegex(@"\A[0-9]{4}-[0-9]{2}-[0-9]{2}\z", RegexOptions.CultureInvariant, matchTimeoutMilliseconds: 1000)]
    private static partial Regex RevisionShape();
}
