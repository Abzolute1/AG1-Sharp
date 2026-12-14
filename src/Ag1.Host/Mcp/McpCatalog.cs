using Ag1.Domain.Errors;
using Ag1.Domain.Ids;
using Ag1.Domain.Ports;
using Ag1.Domain.Secrets;
using Ag1.Host.Control;
using Ag1.Journal;
using Ag1.Journal.Rows;
using Ag1.Mcp;
using Ag1.Mcp.Trust;
using Ag1.Mcp.Wire;

namespace Ag1.Host.Mcp;

/// <summary>
/// The registered servers as the owner reaches them (P7.4 contracts 3 and 4; plan revisions 111 and 112, design notes
/// C10, C11; audit 2026-12-02 T3, item 7): a server's catalog read from a start of its own, apart from any session, its drift
/// recorded; a test that reports how a start, the handshake and the listing went, in words; and the live servers of the sessions.
/// What the owner is answered may carry the server's stderr, redacted, which the model is never given.
/// </summary>
internal sealed class McpCatalog
{
    private readonly McpRegistry _registry;
    private readonly McpConnector _connector;
    private readonly McpCatalogCache _cache;
    private readonly IIdSource _ids;
    private readonly TimeProvider _time;

    public McpCatalog(IContainmentLauncher launcher, ISecretVault vault, HostControl control, JournalReader reader, IIdSource ids, TimeProvider time, string version, IEgressClient egress)
    {
        _registry = new McpRegistry(control, reader);
        _connector = new McpConnector(launcher, vault, _registry, time, version, egress);
        _cache = new McpCatalogCache();
        _ids = ids;
        _time = time;
        Live = new McpServerHost(_registry, _connector, _cache);
    }

    private McpCatalog(McpCatalog from, McpConnector connector)
    {
        _registry = from._registry;
        _connector = connector;
        _cache = from._cache;
        _ids = from._ids;
        _time = from._time;
        Live = from.Live;
    }

    /// <summary>The live servers of the sessions.</summary>
    public McpServerHost Live { get; }

    /// <summary>What the journal holds of the servers.</summary>
    public McpRegistry Registry => _registry;

    /// <summary>Told a server's name and what changed of it whenever one changes (2026-12-03): the Host sends it as <c>mcp.changed</c>.</summary>
    public Action<string, string>? Changed
    {
        get => _registry.Changed;
        set => _registry.Changed = value;
    }

    /// <summary>The same catalog, its servers started through <paramref name="other"/>: a test's launcher on the way.</summary>
    public McpCatalog WithLauncher(IContainmentLauncher other) => new(this, _connector.WithLauncher(other));

    /// <summary>What <c>mcp.list</c> adds to each server: whether it is off and where it came from in the catalog (2026-12-03).</summary>
    public Func<Contracts.Ipc.McpServerBody, Contracts.Ipc.McpServerBody>? Describe { get; set; }

    /// <summary>Told the name of a server the owner removed (2026-12-03).</summary>
    public Action<string>? Removed { get; set; }

    /// <summary>Starts <paramref name="name"/> for <paramref name="workspaceId"/> in a session of its own, lists its tools and records their drift.</summary>
    /// <exception cref="McpException">The server is unknown, disabled, drifted or unreadable, or its catalog failed.</exception>
    /// <exception cref="Ag1Exception">A vault reference is not held, or the launch was refused.</exception>
    public Task<McpCatalogRead> ReadAsync(string name, WorkspaceId workspaceId, CancellationToken cancellationToken) =>
        ReadAsync(name, workspaceId, SessionId.New(_ids), cancellationToken);

    /// <summary>The same read for a client that may name no workspace: one is needed for a stdio server only (2026-12-03).</summary>
    /// <exception cref="McpException">A stdio server was named without a workspace, or as <see cref="ReadAsync(string, WorkspaceId, CancellationToken)"/>.</exception>
    public async Task<McpCatalogRead> ReadAsync(string name, WorkspaceId? workspaceId, CancellationToken cancellationToken)
    {
        if (workspaceId is { } workspace)
        {
            return await ReadAsync(name, workspace, cancellationToken).ConfigureAwait(false);
        }

        (_, McpServerDefinition definition) = await _registry.ServerAsync(name, cancellationToken).ConfigureAwait(false);
        return definition is McpStdioDefinition
            ? throw new McpException(ErrorCodes.McpRegistrationInvalid, StdioNeedsWorkspace)
            : await ReadAsync(name, default(WorkspaceId), cancellationToken).ConfigureAwait(false);
    }

    /// <summary>Why a stdio server was not started without a workspace.</summary>
    private const string StdioNeedsWorkspace = "A stdio server is started for a granted workspace: name one.";

    /// <summary>The same read, the server started in <paramref name="sessionId"/>'s scratch.</summary>
    public async Task<McpCatalogRead> ReadAsync(string name, WorkspaceId workspaceId, SessionId sessionId, CancellationToken cancellationToken)
    {
        (McpServerRow server, McpServerDefinition definition) = await _registry.ServerAsync(name, cancellationToken).ConfigureAwait(false);
        IReadOnlyList<McpToolDefinition> listed;
        McpConnection connection = await _connector.ConnectAsync(definition, workspaceId, sessionId, cancellationToken, forOwner: true).ConfigureAwait(false);
        await using (connection.ConfigureAwait(false))
        {
            listed = await WithStderrAsync(connection, () => connection.Client.ListToolsAsync(cancellationToken)).ConfigureAwait(false);
        }

        _cache.Keep(name, server.IdentityDigest, listed);
        return new McpCatalogRead(definition, server.IdentityDigest, await _registry.DriftAsync(name, listed, cancellationToken).ConfigureAwait(false));
    }

    /// <summary>
    /// Starts <paramref name="name"/> apart from any session, initializes it, lists its tools and ends it, and says how each step went
    /// (audit 2026-12-02, item 7). A failure is reported, not thrown: the owner is told in words what went wrong, with the server's
    /// stderr. A stdio server needs a granted workspace to be started for; an HTTP server does not.
    /// </summary>
    public async Task<McpTestReport> TestAsync(string name, WorkspaceId? workspaceId, CancellationToken cancellationToken)
    {
        McpServerRow server;
        McpServerDefinition definition;
        try
        {
            (server, definition) = await _registry.ServerAsync(name, cancellationToken).ConfigureAwait(false);
        }
        catch (McpException refused)
        {
            return McpTestReport.Failed(name, "registration", refused);
        }

        if (definition is McpStdioDefinition && workspaceId is null)
        {
            return McpTestReport.Failed(name, "start", new McpException(ErrorCodes.McpRegistrationInvalid, StdioNeedsWorkspace));
        }

        long began = _time.GetTimestamp();
        McpConnection connection;
        try
        {
            connection = await _connector.ConnectAsync(definition, workspaceId ?? default, SessionId.New(_ids), cancellationToken, forOwner: true).ConfigureAwait(false);
        }
        catch (Ag1Exception failed)
        {
            return McpTestReport.Failed(name, "start and handshake", failed);
        }

        await using (connection.ConfigureAwait(false))
        {
            TimeSpan started = _time.GetElapsedTime(began);
            long listing = _time.GetTimestamp();
            try
            {
                IReadOnlyList<McpToolDefinition> listed = await connection.Client.ListToolsAsync(cancellationToken).ConfigureAwait(false);
                _cache.Keep(name, server.IdentityDigest, listed);
                IReadOnlyList<McpListedTool> tools = await _registry.DriftAsync(name, listed, cancellationToken).ConfigureAwait(false);
                return new McpTestReport(name, definition, connection.Info, tools, started, _time.GetElapsedTime(listing), connection.StderrText(Redactor.Shared), null, null);
            }
            catch (Ag1Exception failed)
            {
                return McpTestReport.Failed(name, "listing its tools", failed) with { Definition = definition, Server = connection.Info, Stderr = connection.StderrText(Redactor.Shared) };
            }
        }
    }

    /// <summary>
    /// Tests <paramref name="candidate"/>, a server not registered (2026-12-03), as <see cref="TestAsync"/> tests a registered one:
    /// nothing is recorded of it or of its tools, which all stand unapproved (or refused, for a name or size AG1 Sharp does not take).
    /// </summary>
    public async Task<McpTestReport> TestCandidateAsync(McpServerDefinition candidate, WorkspaceId? workspaceId, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(candidate);
        if (candidate is McpStdioDefinition && workspaceId is null)
        {
            return McpTestReport.Failed(candidate.Name, "start", new McpException(ErrorCodes.McpRegistrationInvalid, StdioNeedsWorkspace));
        }

        long began = _time.GetTimestamp();
        McpConnection connection;
        try
        {
            connection = await _connector.ConnectAsync(candidate, workspaceId ?? default, SessionId.New(_ids), cancellationToken, forOwner: true, candidate: true).ConfigureAwait(false);
        }
        catch (Ag1Exception failed)
        {
            return McpTestReport.Failed(candidate.Name, "start and handshake", failed) with { Definition = candidate };
        }

        await using (connection.ConfigureAwait(false))
        {
            TimeSpan started = _time.GetElapsedTime(began);
            long listing = _time.GetTimestamp();
            try
            {
                IReadOnlyList<McpToolDefinition> listed = await connection.Client.ListToolsAsync(cancellationToken).ConfigureAwait(false);
                McpListedTool[] tools = [.. listed.Select(static tool => new McpListedTool(tool, McpToolDigest.Of(tool), McpRegistry.RefusalOf(tool) is null ? McpToolState.Unapproved : McpToolState.Refused, null))];
                return new McpTestReport(candidate.Name, candidate, connection.Info, tools, started, _time.GetElapsedTime(listing), connection.StderrText(Redactor.Shared), null, null);
            }
            catch (Ag1Exception failed)
            {
                return McpTestReport.Failed(candidate.Name, "listing its tools", failed) with { Definition = candidate, Server = connection.Info, Stderr = connection.StderrText(Redactor.Shared) };
            }
        }
    }

    /// <summary>The work, a stdio server's stderr attached to its failure: the owner reads it, never the model.</summary>
    private static async Task<T> WithStderrAsync<T>(McpConnection connection, Func<Task<T>> work)
    {
        try
        {
            return await work().ConfigureAwait(false);
        }
        catch (McpException failed) when (connection.StderrText(Redactor.Shared) is { Length: > 0 } stderr)
        {
            throw new McpException(failed.Code, $"{failed.Message} Its stderr ended with: {stderr}", failed);
        }
    }
}
