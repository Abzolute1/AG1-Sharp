using System.Text.Json;
using Ag1.Domain.Containment;
using Ag1.Domain.Primitives;

namespace Ag1.Mcp.Trust;

/// <summary>
/// A stdio server's definition (P7.4 contracts 2 and 3; plan revision 109, design notes C8): the executable's final
/// path and SHA-256 as read at registration, its arguments, its variables by name and vault reference, its tier. Its working
/// directory is the session scratch (C6), written as such so that registration shows it.
/// </summary>
/// <param name="Name">The server's name.</param>
/// <param name="Executable">The executable's final path.</param>
/// <param name="ExecutableSha256">The executable's SHA-256, read when the owner registered it.</param>
/// <param name="Arguments">The argument vector.</param>
/// <param name="Variables">Each variable's name and the vault reference that supplies its value.</param>
/// <param name="Tier">The tier the server runs in.</param>
/// <param name="Lifecycle">How long it lives unused and its calls may take; the defaults when null (audit 2026-12-02 T3).</param>
/// <param name="Environment">
/// Variables whose values are not secret, given as they are (2026-12-03): a setting a catalog entry asks for, such as a mode or a port.
/// Written into the canonical form only when there is one, so that a definition without any keeps the identity it had.
/// </param>
public sealed record McpStdioDefinition(
    string Name,
    string Executable,
    Sha256Digest ExecutableSha256,
    IReadOnlyList<string> Arguments,
    IReadOnlyDictionary<string, string> Variables,
    ContainmentTier Tier,
    McpLifecycle? Lifecycle = null,
    IReadOnlyDictionary<string, string>? Environment = null) : McpServerDefinition(Name)
{
    /// <summary>What the working directory is shown as: the one every contained child has.</summary>
    public const string WorkingDirectory = "session scratch";

    /// <inheritdoc/>
    public override string Transport => "stdio";

    /// <inheritdoc/>
    public override McpLifecycle Life => Lifecycle ?? McpLifecycle.Default;

    /// <summary>
    /// Why this server cannot be started, or null when it can (audit 2026-12-02 T5): no sandbox tier has the network, so a stdio server
    /// registered for the network tier would be told it has what it has not. A networked server is reached over HTTP, or runs with the
    /// user's full rights (T4, 2026-12-03), which the owner chose and was told the risk of.
    /// </summary>
    public string? StartRefusal() => Tier == ContainmentTier.WriteNet ? NetworkRefusal : null;

    /// <summary>What a stdio server registered, or asked to be registered, for the network tier is told.</summary>
    public const string NetworkRefusal =
        "A stdio MCP server cannot have the network in a sandbox: no sandbox tier has it. Register it in T1 or T2, reach a networked "
        + "server over HTTP (ag1s mcp add http), which goes through the Host's egress to its registered origin only, or run it with your "
        + "full rights (T4), where it can reach anything you can.";

    /// <inheritdoc/>
    protected override void WriteMembers(Utf8JsonWriter writer)
    {
        ArgumentNullException.ThrowIfNull(writer);
        writer.WriteString("executable", Executable);
        writer.WriteString("executableSha256", ExecutableSha256.ToString());
        writer.WriteStartArray("arguments");
        foreach (string argument in Arguments)
        {
            writer.WriteStringValue(argument);
        }

        writer.WriteEndArray();
        writer.WriteStartObject("variables");
        foreach (KeyValuePair<string, string> variable in Variables)
        {
            writer.WriteString(variable.Key, variable.Value);
        }

        writer.WriteEndObject();
        if (Environment is { Count: > 0 } plain)
        {
            writer.WriteStartObject("environment");
            foreach (KeyValuePair<string, string> variable in plain)
            {
                writer.WriteString(variable.Key, variable.Value);
            }

            writer.WriteEndObject();
        }

        writer.WriteString("tier", "T" + ((int)Tier).ToString(System.Globalization.CultureInfo.InvariantCulture));
        writer.WriteString("workingDirectory", WorkingDirectory);
        Life.WriteTo(writer);
    }
}
