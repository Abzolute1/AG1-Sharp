using Ag1.Domain.Primitives;
using Ag1.Mcp.Trust;

namespace Ag1.Host.Mcp;

/// <summary>A server's catalog as one read found it (plan revision 111, design notes C10).</summary>
/// <param name="Definition">The server's definition, read back from its registration.</param>
/// <param name="IdentityDigest">Its identity digest.</param>
/// <param name="Tools">Its tools, in its order, each with how it stands after the read's drift was recorded.</param>
internal sealed record McpCatalogRead(McpServerDefinition Definition, Sha256Digest IdentityDigest, IReadOnlyList<McpListedTool> Tools);
