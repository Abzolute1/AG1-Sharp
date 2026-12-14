using Ag1.Domain.Ids;
using Ag1.Domain.Primitives;

namespace Ag1.Contracts.Events;

// Journal schema 9 (P7.4 contracts 3, 4 and 10; plan revision 109, design notes C8): MCP servers and their tools, on
// the policy stream, beside the host-control approvals that record them. Never a value from the vault: only its references.

/// <summary><c>mcp.server_registered</c>: <paramref name="Name"/> is registered, or registered again, with <paramref name="Definition"/>.</summary>
/// <param name="Name">The server's name, its key.</param>
/// <param name="Definition">Its definition in canonical JSON (AG1-CJ1), all that registration showed.</param>
/// <param name="IdentityDigest">The SHA-256 of <paramref name="Definition"/>'s bytes.</param>
public sealed record McpServerRegistered(string Name, string Definition, Sha256Digest IdentityDigest) : EventPayload;

/// <summary><c>mcp.server_drifted</c>: the executable started for <paramref name="Name"/> is not the one registered; it is disabled.</summary>
/// <param name="Name">The server's name.</param>
/// <param name="ExpectedSha256">The executable's SHA-256 as registered.</param>
/// <param name="ActualSha256">The SHA-256 of the executable the launcher pinned.</param>
public sealed record McpServerDrifted(string Name, Sha256Digest ExpectedSha256, Sha256Digest ActualSha256) : EventPayload;

/// <summary><c>mcp.tool_approved</c>: <paramref name="Tool"/> of <paramref name="Server"/> is approved under its metadata digest.</summary>
/// <param name="Server">The server's name.</param>
/// <param name="Tool">The tool's name.</param>
/// <param name="MetadataDigest">The SHA-256 of AG1-CJ1 of the tool's <c>{name, description, inputSchema}</c>.</param>
/// <param name="Permission"><c>ask</c>, <c>allow</c> or <c>deny</c>.</param>
/// <param name="Effect"><c>read</c>, <c>write</c>, <c>unknown</c> or <c>consequential</c>.</param>
public sealed record McpToolApproved(string Server, string Tool, Sha256Digest MetadataDigest, string Permission, string Effect) : EventPayload;

/// <summary><c>mcp.tool_drifted</c>: <paramref name="Tool"/> is listed with other metadata than it was approved under; it is unapproved.</summary>
/// <param name="Server">The server's name.</param>
/// <param name="Tool">The tool's name.</param>
/// <param name="ApprovedDigest">The metadata digest it was approved under.</param>
/// <param name="ListedDigest">The metadata digest it is listed with now.</param>
public sealed record McpToolDrifted(string Server, string Tool, Sha256Digest ApprovedDigest, Sha256Digest ListedDigest) : EventPayload;

/// <summary>
/// <c>mcp.called</c>: operation <paramref name="OperationId"/> called <paramref name="Tool"/> of <paramref name="Server"/> once, on the
/// session's stream (P7.4 contract 5; plan revision 112, design notes C11). The response itself is an artifact.
/// </summary>
/// <param name="OperationId">The call's operation, started on this session.</param>
/// <param name="Server">The server's name.</param>
/// <param name="Tool">The tool's name.</param>
/// <param name="IdentityDigest">The server's identity digest the call was approved under.</param>
/// <param name="MetadataDigest">The tool's metadata digest it was approved under, and listed with before the call.</param>
/// <param name="ArgumentsSha256">The SHA-256 of the canonical arguments sent.</param>
/// <param name="ResponseSha256">The SHA-256 of the response's bytes as the server sent them.</param>
/// <param name="IsError">Whether the server called the result an error.</param>
public sealed record McpCalled(OperationId OperationId, string Server, string Tool, Sha256Digest IdentityDigest, Sha256Digest MetadataDigest, Sha256Digest ArgumentsSha256, Sha256Digest ResponseSha256, bool IsError) : EventPayload;
