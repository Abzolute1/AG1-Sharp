using System.Buffers;
using System.Text.Json;
using Ag1.Domain.Canonical;
using Ag1.Domain.Primitives;
using Ag1.Mcp.Wire;

namespace Ag1.Mcp.Trust;

/// <summary>
/// A tool's metadata digest (P7.4 contract 4; plan revision 109, design notes C8): the SHA-256 of AG1-CJ1 of
/// <c>{name, description, inputSchema}</c>, the description absent when the server gave none. Any change of them makes the tool
/// unapproved again.
/// </summary>
public static class McpToolDigest
{
    /// <summary>The digest of <paramref name="tool"/>.</summary>
    public static Sha256Digest Of(McpToolDefinition tool)
    {
        ArgumentNullException.ThrowIfNull(tool);
        var buffer = new ArrayBufferWriter<byte>();
        using (var writer = new Utf8JsonWriter(buffer))
        {
            writer.WriteStartObject();
            writer.WriteString("name", tool.Name);
            if (tool.Description is { } description)
            {
                writer.WriteString("description", description);
            }

            writer.WritePropertyName("inputSchema");
            tool.InputSchema.WriteTo(writer);
            writer.WriteEndObject();
        }

        return Sha256Digest.Compute(CanonicalJson.Canonicalize(buffer.WrittenSpan));
    }
}
