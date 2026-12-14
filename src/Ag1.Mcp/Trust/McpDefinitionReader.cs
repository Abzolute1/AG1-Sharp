using System.Text;
using System.Text.Json;
using Ag1.Domain.Containment;
using Ag1.Domain.Errors;
using Ag1.Domain.Primitives;
using Ag1.Domain.Providers;

namespace Ag1.Mcp.Trust;

/// <summary>
/// Reads a server's definition back from the canonical form its registration stored (plan revision 111,
/// design notes C10). What it reads must write back to exactly the bytes it was read from, so nothing the
/// registration showed is lost or added on the way.
/// </summary>
public static class McpDefinitionReader
{
    /// <summary>The definition stored as <paramref name="canonical"/>.</summary>
    /// <exception cref="FormatException">The text is not a definition, or does not write back to itself.</exception>
    public static McpServerDefinition Parse(string canonical)
    {
        ArgumentNullException.ThrowIfNull(canonical);
        McpServerDefinition definition;
        try
        {
            using JsonDocument document = JsonDocument.Parse(canonical);
            JsonElement root = document.RootElement;
            string name = root.GetProperty("name").GetString()!;
            definition = root.GetProperty("transport").GetString() switch
            {
                "stdio" => Stdio(name, root),
                "http" => Http(name, root),
                _ => throw new FormatException("A definition's transport is stdio or http."),
            };
        }
        catch (Exception unreadable) when (unreadable is JsonException or KeyNotFoundException or InvalidOperationException or UriFormatException or MalformedValueException or FormatException)
        {
            throw new FormatException("A stored MCP server definition could not be read.", unreadable);
        }

        return definition.Canonical().AsSpan().SequenceEqual(Encoding.UTF8.GetBytes(canonical))
            ? definition
            : throw new FormatException("A stored MCP server definition does not write back to itself.");
    }

    private static McpStdioDefinition Stdio(string name, JsonElement root)
    {
        var variables = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (JsonProperty variable in root.GetProperty("variables").EnumerateObject())
        {
            variables[variable.Name] = variable.Value.GetString()!;
        }

        ContainmentTier tier = root.GetProperty("tier").GetString() switch
        {
            "T1" => ContainmentTier.ReadOnly,
            "T2" => ContainmentTier.Write,
            "T3" => ContainmentTier.WriteNet,
            "T4" => ContainmentTier.HostControl,
            _ => throw new FormatException("A stdio server runs in tier T1, T2, T3 or T4."),
        };
        Dictionary<string, string>? environment = null;
        if (root.TryGetProperty("environment", out JsonElement plain))
        {
            environment = new Dictionary<string, string>(StringComparer.Ordinal);
            foreach (JsonProperty variable in plain.EnumerateObject())
            {
                environment[variable.Name] = variable.Value.GetString()!;
            }
        }

        return new McpStdioDefinition(
            name,
            root.GetProperty("executable").GetString()!,
            Sha256Digest.Parse(root.GetProperty("executableSha256").GetString()!),
            [.. root.GetProperty("arguments").EnumerateArray().Select(static argument => argument.GetString()!)],
            variables,
            tier,
            Lifecycle(root),
            environment);
    }

    private static McpLifecycle? Lifecycle(JsonElement root) => McpLifecycle.Read(root) is { IsDefault: false } given ? given : null;

    private static McpHttpDefinition Http(string name, JsonElement root) => new(
        name,
        new Uri(root.GetProperty("endpoint").GetString()!, UriKind.Absolute),
        [.. root.GetProperty("headers").EnumerateArray().Select(static header => new SecretHeader(header.GetProperty("name").GetString()!, header.GetProperty("secret").GetString()!, header.GetProperty("prefix").GetString()!))],
        Lifecycle(root));
}
