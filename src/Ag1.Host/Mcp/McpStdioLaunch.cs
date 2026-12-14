using Ag1.Domain.Containment;
using Ag1.Domain.Ids;

namespace Ag1.Host.Mcp;

/// <summary>How one stdio MCP server is started (plan revision 107, design notes C6; audit 2026-12-02 T3).</summary>
/// <param name="Tier">The server's registered tier.</param>
/// <param name="WorkspaceId">The workspace of the session the operation belongs to.</param>
/// <param name="SessionId">The session; its scratch directory is the server's working directory.</param>
/// <param name="Executable">The registered executable's absolute path.</param>
/// <param name="Arguments">The registered argument vector.</param>
/// <param name="Variables">The variables supplied from the vault by their registered names, or null for none.</param>
/// <param name="OperationLimit">How long it may live; the launch's wall-clock limit adds the start's allowance to it, at most a day.</param>
internal sealed record McpStdioLaunch(
    ContainmentTier Tier,
    WorkspaceId WorkspaceId,
    SessionId SessionId,
    string Executable,
    IReadOnlyList<string> Arguments,
    IReadOnlyDictionary<string, string>? Variables,
    TimeSpan OperationLimit);
