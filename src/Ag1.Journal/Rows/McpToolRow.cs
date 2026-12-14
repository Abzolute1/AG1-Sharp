using Ag1.Domain.Primitives;

namespace Ag1.Journal.Rows;

/// <summary>One row of the <c>mcp_tools</c> projection (journal schema 9; plan revision 109, design notes C8).</summary>
/// <param name="Server">The server's name.</param>
/// <param name="Tool">The tool's name.</param>
/// <param name="MetadataDigest">The metadata digest it was approved under.</param>
/// <param name="Permission"><c>ask</c>, <c>allow</c> or <c>deny</c>.</param>
/// <param name="Effect"><c>read</c>, <c>write</c>, <c>unknown</c> or <c>consequential</c>.</param>
/// <param name="Approved">Whether it is approved; false once it drifted.</param>
/// <param name="ChangedSeq">The seq of the event that changed it last.</param>
public sealed record McpToolRow(string Server, string Tool, Sha256Digest MetadataDigest, string Permission, string Effect, bool Approved, Seq ChangedSeq);
