using Ag1.Domain.Primitives;
using Ag1.Journal.Rows;
using Ag1.Mcp.Wire;

namespace Ag1.Host.Mcp;

/// <summary>One tool a server listed (plan revision 111, design notes C10).</summary>
/// <param name="Definition">Its name, description and input schema, as the server listed them.</param>
/// <param name="MetadataDigest">Their digest (C8).</param>
/// <param name="State">How it stands once the read's drift was recorded.</param>
/// <param name="Approval">Its row when it is approved under this digest, otherwise null.</param>
internal sealed record McpListedTool(McpToolDefinition Definition, Sha256Digest MetadataDigest, McpToolState State, McpToolRow? Approval);
