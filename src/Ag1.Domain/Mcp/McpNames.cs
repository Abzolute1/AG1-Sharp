using System.Text.RegularExpressions;

namespace Ag1.Domain.Mcp;

/// <summary>
/// The names of MCP servers and tools (P7.4 contracts 3 and 4; plan revision 109, design notes C8). A server's
/// name is its key: a lower-case letter, then up to 31 lower-case letters, digits, underscores or hyphens. A tool's is the
/// server's own, 1 to 128 characters.
/// </summary>
public static partial class McpNames
{
    /// <summary>The longest tool name, in characters (contract 1's catalog rule).</summary>
    public const int MaxToolNameLength = 128;

    /// <summary>Whether <paramref name="name"/> is a server's name.</summary>
    public static bool IsServerName(string? name) => name is not null && ServerName().IsMatch(name);

    /// <summary>Whether <paramref name="name"/> is a tool's name.</summary>
    public static bool IsToolName(string? name) => name is { Length: >= 1 and <= MaxToolNameLength };

    [GeneratedRegex(@"\A[a-z][a-z0-9_-]{0,31}\z", RegexOptions.CultureInvariant, matchTimeoutMilliseconds: 1000)]
    private static partial Regex ServerName();
}
