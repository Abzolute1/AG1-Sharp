using System.Collections.Concurrent;
using Ag1.Domain.Ids;
using Ag1.Domain.Ports;
using Ag1.Domain.Secrets;

namespace Ag1.Host.Mcp;

/// <summary>
/// The live MCP servers of every loaded session (audit 2026-12-02 T3, T13). A session's servers are kept with it and end with it;
/// they also end, so that none outlives its authority, when the owner removes, registers again or disables a server, when a
/// session's workspace is revoked, and when the policy changes (its mode with it), after which the next use starts them under the
/// new policy. A change of the session's taint ends nothing: no tier has the network, so a stdio server can send nothing out, and
/// every call to an HTTP server is decided again under the taint by the Kernel.
/// </summary>
internal sealed class McpServerHost(McpRegistry registry, McpConnector connector, McpCatalogCache cache) : IMcpSessions, IAsyncDisposable
{
    private readonly ConcurrentDictionary<SessionId, SessionMcpServers> _sessions = new();

    /// <summary>What the journal holds of the servers.</summary>
    public McpRegistry Registry => registry;

    /// <summary>How the servers are connected to.</summary>
    public McpConnector Connector { get; private set; } = connector;

    /// <summary>The catalogs listed last.</summary>
    public McpCatalogCache Cache => cache;

    /// <summary>The servers of the sessions loaded now, by session.</summary>
    public IReadOnlyDictionary<SessionId, SessionMcpServers> Sessions => _sessions;

    /// <summary>Runs the live servers started from now on <paramref name="time"/>: a test's own clock for their idle times and calls.</summary>
    public void UseTime(TimeProvider time) => Connector = Connector.WithTime(time);

    /// <summary>The servers of <paramref name="sessionId"/>, made when it has none.</summary>
    public SessionMcpServers Open(SessionId sessionId) => _sessions.GetOrAdd(sessionId, id => new SessionMcpServers(this, id));

    /// <inheritdoc/>
    public async Task<IMcpServers?> ForSessionAsync(SessionId sessionId, CancellationToken cancellationToken) =>
        (await registry.Reader.ListMcpServersAsync(cancellationToken).ConfigureAwait(false)).Any(static server => server.Enabled) ? Open(sessionId) : null;

    /// <inheritdoc/>
    public async Task EndSessionAsync(SessionId sessionId)
    {
        if (_sessions.TryRemove(sessionId, out SessionMcpServers? servers))
        {
            await servers.DisposeAsync().ConfigureAwait(false);
        }
    }

    /// <inheritdoc/>
    public async Task PolicyChangedAsync()
    {
        foreach (SessionMcpServers servers in _sessions.Values)
        {
            await servers.EndAllAsync().ConfigureAwait(false);
        }
    }

    /// <summary>Ends <paramref name="server"/> in every session and forgets its catalog: the owner removed or changed it.</summary>
    public async Task EndServerAsync(string server)
    {
        cache.Forget(server);
        foreach (SessionMcpServers servers in _sessions.Values)
        {
            await servers.EndServerAsync(server).ConfigureAwait(false);
        }
    }

    /// <summary>Ends the servers of every session of <paramref name="workspaceId"/>, whose grant is being revoked.</summary>
    public async Task EndWorkspaceAsync(WorkspaceId workspaceId)
    {
        foreach (SessionMcpServers servers in _sessions.Values.Where(servers => servers.WorkspaceId == workspaceId))
        {
            await servers.EndAllAsync().ConfigureAwait(false);
        }
    }

    /// <summary>The stderr ring of each live instance of <paramref name="server"/>, by session, redacted: for the owner alone.</summary>
    public IReadOnlyList<(SessionId Session, int? Pid, string Text)> Stderr(string server, Redactor redactor) =>
        [.. _sessions.Values
            .Select(servers => (servers.SessionId, Live: servers.Servers.GetValueOrDefault(server)))
            .Where(static found => found.Live is { IsLive: true })
            .Select(found => (found.SessionId, found.Live!.Pid, found.Live.Stderr(redactor)))];

    public async ValueTask DisposeAsync()
    {
        foreach (SessionId session in _sessions.Keys)
        {
            await EndSessionAsync(session).ConfigureAwait(false);
        }
    }
}
