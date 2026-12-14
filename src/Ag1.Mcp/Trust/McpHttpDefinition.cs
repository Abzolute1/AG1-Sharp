using System.Text.Json;
using Ag1.Domain.Providers;

namespace Ag1.Mcp.Trust;

/// <summary>
/// An HTTP server's definition (P7.4 contracts 2 and 3; plan revision 109, design notes C8): its https endpoint and
/// the headers whose values the vault supplies, each a name, a vault reference and a prefix.
/// </summary>
/// <param name="Name">The server's name.</param>
/// <param name="Endpoint">The endpoint, https as C7 requires.</param>
/// <param name="Headers">The headers the vault supplies.</param>
/// <param name="Lifecycle">How long its session lives unused and its calls may take; the defaults when null (audit 2026-12-02 T3).</param>
public sealed record McpHttpDefinition(string Name, Uri Endpoint, IReadOnlyList<SecretHeader> Headers, McpLifecycle? Lifecycle = null) : McpServerDefinition(Name)
{
    /// <inheritdoc/>
    public override string Transport => "http";

    /// <inheritdoc/>
    public override McpLifecycle Life => Lifecycle ?? McpLifecycle.Default;

    /// <inheritdoc/>
    protected override void WriteMembers(Utf8JsonWriter writer)
    {
        ArgumentNullException.ThrowIfNull(writer);
        writer.WriteString("endpoint", Endpoint.AbsoluteUri);
        writer.WriteStartArray("headers");
        foreach (SecretHeader header in Headers)
        {
            writer.WriteStartObject();
            writer.WriteString("name", header.Name);
            writer.WriteString("prefix", header.Prefix);
            writer.WriteString("secret", header.SecretRef);
            writer.WriteEndObject();
        }

        writer.WriteEndArray();
        Life.WriteTo(writer);
    }
}
