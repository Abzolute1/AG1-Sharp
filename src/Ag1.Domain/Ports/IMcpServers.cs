using Ag1.Domain.Ids;
using Ag1.Domain.Mcp;

namespace Ag1.Domain.Ports;

/// <summary>
/// The registered MCP servers, as one session's Kernel reaches them (P7.4 contract 5; plan revision 112,
/// design notes C11). The Host holds the servers, their trust and their starts; the Kernel holds the operation.
/// </summary>
public interface IMcpServers
{
    /// <summary>The owner's grant of <paramref name="tool"/>, from the journal alone and never from the server; null when it has none.</summary>
    ValueTask<McpGrant?> FindAsync(string server, string tool, CancellationToken cancellationToken);

    /// <summary>The tier <paramref name="server"/> runs in, from the journal alone; null when it is not registered and enabled.</summary>
    ValueTask<Containment.ContainmentTier?> TierAsync(string server, CancellationToken cancellationToken);

    /// <summary>
    /// Reads <paramref name="server"/>'s catalog, or, when null, every enabled stdio server's in T1 or T2, in the session's own
    /// scratch, recording drift; a server not read is answered with why.
    /// </summary>
    Task<IReadOnlyList<McpServerListing>> SearchAsync(SessionId sessionId, WorkspaceId workspaceId, string? server, CancellationToken cancellationToken);

    /// <summary>
    /// Starts <paramref name="grant"/>'s server, lists its tools again, and calls the tool once with
    /// <paramref name="arguments"/> unless its metadata is not the grant's; a second call for <paramref name="operationId"/> is
    /// refused before anything starts.
    /// </summary>
    Task<McpCallResponse> CallAsync(OperationId operationId, SessionId sessionId, WorkspaceId workspaceId, McpGrant grant, ReadOnlyMemory<byte> arguments, CancellationToken cancellationToken);
}
