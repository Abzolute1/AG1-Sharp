using System.Buffers;
using System.Text.Json;
using Ag1.Domain.Canonical;
using Ag1.Domain.Primitives;

namespace Ag1.Mcp.Trust;

/// <summary>
/// All that an MCP server's registration shows (P7.4 contract 3; plan revision 109, design notes C8): its name, its
/// transport and what that transport needs, the vault named by reference only. Its canonical form (AG1-CJ1) is stored, and its
/// identity digest is that form's SHA-256, so a change of any part is a new identity.
/// </summary>
/// <param name="Name">The server's name, its key.</param>
public abstract record McpServerDefinition(string Name)
{
    /// <summary><c>stdio</c> or <c>http</c>.</summary>
    public abstract string Transport { get; }

    /// <summary>How long it lives unused and its calls may take (audit 2026-12-02 T3).</summary>
    public abstract McpLifecycle Life { get; }

    /// <summary>The definition in canonical JSON.</summary>
    public byte[] Canonical()
    {
        var buffer = new ArrayBufferWriter<byte>();
        using (var writer = new Utf8JsonWriter(buffer))
        {
            writer.WriteStartObject();
            writer.WriteString("name", Name);
            writer.WriteString("transport", Transport);
            WriteMembers(writer);
            writer.WriteEndObject();
        }

        return CanonicalJson.Canonicalize(buffer.WrittenSpan);
    }

    /// <summary>The SHA-256 of <see cref="Canonical"/>.</summary>
    public Sha256Digest IdentityDigest() => Sha256Digest.Compute(Canonical());

    /// <summary>Writes the members of the transport, after the name and the transport.</summary>
    protected abstract void WriteMembers(Utf8JsonWriter writer);
}
