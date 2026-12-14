using System.Globalization;
using System.Text;
using Ag1.Contracts.Ipc;
using Ag1.Domain.Containment;
using Ag1.Mcp.Trust;

namespace Ag1.Host.Mcp;

/// <summary>
/// What the owner is shown of a server (audit 2026-12-02, item 7): exactly what will run and in which tier, in words, and its
/// lifecycle as numbers. The registration's question, <c>mcp.list</c> and <c>ag1s mcp test</c> say the same.
/// </summary>
internal static class McpWords
{
    /// <summary>What runs: the executable and its arguments, quoted as the launcher passes them, and the tier; or the endpoint.</summary>
    public static string Runs(McpServerDefinition definition)
    {
        ArgumentNullException.ThrowIfNull(definition);
        switch (definition)
        {
            case McpStdioDefinition stdio:
                var line = new StringBuilder(Quote(stdio.Executable));
                foreach (string argument in stdio.Arguments)
                {
                    line.Append(' ').Append(Quote(argument));
                }

                return stdio.Tier == ContainmentTier.HostControl
                    ? line.Append(", with your full rights (T4: not in a sandbox; it can read and change all your files and use the internet), in the session's own folder").ToString()
                    : line.Append(", contained in ").Append(Tier(stdio.Tier)).Append(", in the session's scratch directory").ToString();
            case McpHttpDefinition http:
                return "https requests to " + http.Endpoint.AbsoluteUri + " through the Host's egress, to that origin only";
            default:
                return "an unknown transport";
        }
    }

    /// <summary>A tier in words.</summary>
    public static string Tier(ContainmentTier tier) => tier switch
    {
        ContainmentTier.ReadOnly => "T1 (reads the workspace, writes nothing of it, no network)",
        ContainmentTier.Write => "T2 (reads and writes the workspace, no network)",
        ContainmentTier.WriteNet => "T3, which a stdio server cannot have",
        ContainmentTier.HostControl => "T4 (your full rights, not a sandbox)",
        _ => "no tier",
    };

    /// <summary>The tier's short name, or null over HTTP.</summary>
    public static string? TierName(McpServerDefinition definition) =>
        definition is McpStdioDefinition stdio ? "T" + ((int)stdio.Tier).ToString(CultureInfo.InvariantCulture) : null;

    /// <summary>The lifecycle, every member given.</summary>
    public static McpLifecycleBody Body(McpLifecycle life)
    {
        ArgumentNullException.ThrowIfNull(life);
        return new McpLifecycleBody(life.IdleSeconds, life.CallSeconds, life.CallMaxSeconds, new Dictionary<string, int>(life.ToolSeconds, StringComparer.Ordinal));
    }

    /// <summary>The lifecycle a registration asks for, its defaults where it says nothing.</summary>
    public static McpLifecycle? Lifecycle(McpLifecycleBody? body)
    {
        if (body is null)
        {
            return null;
        }

        McpLifecycle life = McpLifecycle.Default;
        return new McpLifecycle(
            body.IdleSeconds ?? life.IdleSeconds,
            body.CallSeconds ?? life.CallSeconds,
            body.CallMaxSeconds ?? life.CallMaxSeconds,
            body.ToolSeconds is null ? new Dictionary<string, int>(StringComparer.Ordinal) : new Dictionary<string, int>(body.ToolSeconds, StringComparer.Ordinal));
    }

    private static string Quote(string text) =>
        text.Length > 0 && !text.Any(static c => char.IsWhiteSpace(c) || c == '"') ? text : "\"" + text.Replace("\"", "\\\"", StringComparison.Ordinal) + "\"";
}
