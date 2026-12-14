using Ag1.Domain.Primitives;

namespace Ag1.Journal.Rows;

/// <summary>One row of the <c>mcp_servers</c> projection (journal schema 9; plan revision 109, design notes C8).</summary>
/// <param name="Name">The server's name, its key.</param>
/// <param name="Transport"><c>stdio</c> or <c>http</c>.</param>
/// <param name="Definition">Its definition in canonical JSON.</param>
/// <param name="IdentityDigest">The SHA-256 of the definition's bytes.</param>
/// <param name="Enabled">Whether it may be started; false once it drifted.</param>
/// <param name="ChangedSeq">The seq of the event that changed it last.</param>
public sealed record McpServerRow(string Name, string Transport, string Definition, Sha256Digest IdentityDigest, bool Enabled, Seq ChangedSeq);
