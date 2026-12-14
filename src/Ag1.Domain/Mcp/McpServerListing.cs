using Ag1.Domain.Containment;

namespace Ag1.Domain.Mcp;

/// <summary>What a search found of one server (plan revision 112, design notes C11).</summary>
/// <param name="Server">The server's name.</param>
/// <param name="Tier">The tier it runs in; <see cref="ContainmentTier.None"/> for an http server.</param>
/// <param name="Tools">The tools the model can call, in the server's order: approved under the digest listed now, not denied.</param>
/// <param name="Awaiting">How many tools it lists that wait for the owner's approval, or approval again.</param>
/// <param name="Skipped">Why it was not read, or null when it was.</param>
/// <param name="Refused">How many tools it lists whose name or size AG1 Sharp does not take (audit 2026-12-02, item 6).</param>
/// <param name="Cached">Whether the tools are those it listed last, in this session or another, rather than now (audit T3).</param>
public sealed record McpServerListing(string Server, ContainmentTier Tier, IReadOnlyList<McpCallableTool> Tools, int Awaiting, string? Skipped = null, int Refused = 0, bool Cached = false);
