using Ag1.Domain.Ids;
using Ag1.Domain.Ports;

namespace Ag1.Host.Mcp;

/// <summary>
/// The MCP servers as the session directory reaches them (audit 2026-12-02 T3): a session's own on its load, ended with it, and
/// every session's ended when the policy changes.
/// </summary>
internal interface IMcpSessions
{
    /// <summary>The servers of <paramref name="sessionId"/>, or null while none is registered and enabled.</summary>
    Task<IMcpServers?> ForSessionAsync(SessionId sessionId, CancellationToken cancellationToken);

    /// <summary>Ends the live servers of <paramref name="sessionId"/>, which closed or was let go.</summary>
    Task EndSessionAsync(SessionId sessionId);

    /// <summary>Ends every session's live servers: the policy, or its mode, changed.</summary>
    Task PolicyChangedAsync();
}
