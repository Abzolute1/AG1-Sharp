using Ag1.Domain.Containment;
using Ag1.Domain.Primitives;

namespace Ag1.Domain.Mcp;

/// <summary>
/// What the owner approved of one MCP tool, as the journal holds it (P7.4 contracts 4 and 5; plan revision 112,
/// design notes C11): read from the rows alone, so a call to a tool without one is refused without contacting
/// its server.
/// </summary>
/// <param name="Server">The server's name.</param>
/// <param name="Tool">The tool's name.</param>
/// <param name="IdentityDigest">The server's identity digest.</param>
/// <param name="MetadataDigest">The tool's metadata digest it was approved under.</param>
/// <param name="Permission"><c>ask</c> or <c>allow</c>; a tool denied has no grant.</param>
/// <param name="Effect"><c>read</c>, <c>write</c>, <c>unknown</c> or <c>consequential</c>.</param>
/// <param name="Transport"><c>stdio</c> or <c>http</c>.</param>
/// <param name="Tier">The tier a stdio server runs in; <see cref="ContainmentTier.None"/> for an http server.</param>
public sealed record McpGrant(string Server, string Tool, Sha256Digest IdentityDigest, Sha256Digest MetadataDigest, string Permission, string Effect, string Transport, ContainmentTier Tier)
{
    /// <summary>Whether every call asks: the permission <c>ask</c>, or an effect of <c>unknown</c> or <c>consequential</c> (F-8).</summary>
    public bool AlwaysAsks => !string.Equals(Permission, McpTrustWords.Allow, StringComparison.Ordinal) || Effect is McpTrustWords.Unknown or McpTrustWords.Consequential;

    /// <summary>What a policy decision reads of this grant: flags only.</summary>
    public Policy.McpFacts Facts => new(AlwaysAsks, string.Equals(Effect, McpTrustWords.Read, StringComparison.Ordinal));
}
