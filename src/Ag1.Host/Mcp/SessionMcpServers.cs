using System.Collections.Concurrent;
using System.Text;
using Ag1.Domain.Containment;
using Ag1.Domain.Errors;
using Ag1.Domain.Ids;
using Ag1.Domain.Mcp;
using Ag1.Domain.Ports;
using Ag1.Journal.Rows;
using Ag1.Mcp;
using Ag1.Mcp.Client;
using Ag1.Mcp.Trust;
using Ag1.Mcp.Wire;

namespace Ag1.Host.Mcp;

/// <summary>
/// The registered MCP servers as one session's Kernel reaches them (P7.4 contract 5; plan revision 112, design notes
/// C11; audit 2026-12-02 T3, T5, T10): a grant read from the journal alone; a search that names no server answered from the catalogs
/// already listed, never starting one; a search that names one, and a call, on the session's own live server; a call sent once for
/// its operation, a second refused before anything is sent. A call refused before its request was written is a
/// <see cref="ToolException"/>, so that the Kernel records that nothing was done; one that failed after is the server's failure,
/// of unknown effect (audit K1).
/// </summary>
internal sealed class SessionMcpServers(McpServerHost host, SessionId sessionId) : IMcpServers, IAsyncDisposable
{
    private readonly ConcurrentDictionary<string, McpLiveServer> _servers = new(StringComparer.Ordinal);
    private readonly HashSet<OperationId> _called = [];
    private readonly Lock _gate = new();
    private WorkspaceId? _workspace;
    private bool _closed;

    /// <summary>The session the servers are kept for.</summary>
    public SessionId SessionId => sessionId;

    /// <summary>The workspace the session's servers are started for, once one was.</summary>
    public WorkspaceId? WorkspaceId => _workspace;

    /// <summary>The live servers of the session, by name.</summary>
    public IReadOnlyDictionary<string, McpLiveServer> Servers => _servers;

    /// <inheritdoc/>
    public async ValueTask<McpGrant?> FindAsync(string server, string tool, CancellationToken cancellationToken)
    {
        McpServerRow? row = (await host.Registry.Reader.ListMcpServersAsync(cancellationToken).ConfigureAwait(false)).FirstOrDefault(found => string.Equals(found.Name, server, StringComparison.Ordinal));
        McpToolRow? approved = (await host.Registry.Reader.ListMcpToolsAsync(cancellationToken).ConfigureAwait(false))
            .FirstOrDefault(found => string.Equals(found.Server, server, StringComparison.Ordinal) && string.Equals(found.Tool, tool, StringComparison.Ordinal));
        if (row is not { Enabled: true } || host.Registry.IsOff(server) || approved is not { Approved: true } || string.Equals(approved.Permission, McpTrustWords.Deny, StringComparison.Ordinal))
        {
            return null;
        }

        return new McpGrant(server, tool, row.IdentityDigest, approved.MetadataDigest, approved.Permission, approved.Effect, row.Transport, TierOf(row));
    }

    /// <inheritdoc/>
    public async ValueTask<ContainmentTier?> TierAsync(string server, CancellationToken cancellationToken) =>
        (await host.Registry.Reader.ListMcpServersAsync(cancellationToken).ConfigureAwait(false)).FirstOrDefault(row => string.Equals(row.Name, server, StringComparison.Ordinal)) is { Enabled: true } row && !host.Registry.IsOff(server)
            ? TierOf(row)
            : null;

    /// <inheritdoc/>
    public async Task<IReadOnlyList<McpServerListing>> SearchAsync(SessionId sessionId, WorkspaceId workspaceId, string? server, CancellationToken cancellationToken)
    {
        IReadOnlyList<McpServerRow> servers = await host.Registry.Reader.ListMcpServersAsync(cancellationToken).ConfigureAwait(false);
        if (server is not null)
        {
            McpServerRow? named = servers.FirstOrDefault(row => string.Equals(row.Name, server, StringComparison.Ordinal));
            return [named is { Enabled: true } && !host.Registry.IsOff(server) ? await ReadAsync(named, workspaceId, cancellationToken).ConfigureAwait(false)
                : new McpServerListing(server, ContainmentTier.None, [], 0, host.Registry.IsOff(server) ? "it is turned off by the owner" : "it is not registered and enabled")];
        }

        var listings = new List<McpServerListing>();
        foreach (McpServerRow row in servers.Where(row => row.Enabled && !host.Registry.IsOff(row.Name)))
        {
            ContainmentTier tier = TierOf(row);
            IReadOnlyList<McpToolDefinition>? known = _servers.GetValueOrDefault(row.Name)?.CachedTools(row.IdentityDigest) ?? host.Cache.Find(row.Name, row.IdentityDigest);
            listings.Add(tier == ContainmentTier.WriteNet
                ? new McpServerListing(row.Name, tier, [], 0, NetworkTier)
                : known is null
                    ? new McpServerListing(row.Name, tier, [], 0, "its tools were not listed yet: search it by name to start it and list them")
                    : Listing(row.Name, tier, await host.Registry.DriftAsync(row.Name, known, cancellationToken).ConfigureAwait(false), cached: true));
        }

        return listings;
    }

    /// <inheritdoc/>
    public async Task<McpCallResponse> CallAsync(OperationId operationId, SessionId sessionId, WorkspaceId workspaceId, McpGrant grant, ReadOnlyMemory<byte> arguments, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(grant);
        bool sent = false;
        try
        {
            lock (_gate)
            {
                if (!_called.Add(operationId))
                {
                    throw new McpException(ErrorCodes.McpCallRepeated, $"Operation {operationId} already called MCP tool '{grant.Tool}'; a call is sent once, and nothing was sent again.");
                }
            }

            // The server as the grant names it, from the journal, before anything is started for it.
            (McpServerRow row, _) = await host.Registry.ServerAsync(grant.Server, cancellationToken).ConfigureAwait(false);
            if (host.Registry.IsOff(grant.Server))
            {
                throw McpRegistry.Off(grant.Server);
            }

            if (row.IdentityDigest != grant.IdentityDigest)
            {
                throw new McpException(ErrorCodes.McpServerUnavailable, $"MCP server '{grant.Server}' was registered again since its tool '{grant.Tool}' was approved; nothing was called.");
            }

            McpJsonScan.Check(arguments.Span);
            McpCallResult result = await Live(grant.Server, workspaceId).UseAsync(async (connection, definition, tools) =>
            {
                if (definition.IdentityDigest() != grant.IdentityDigest)
                {
                    throw new McpException(ErrorCodes.McpServerUnavailable, $"MCP server '{grant.Server}' was registered again since its tool '{grant.Tool}' was approved; nothing was called.");
                }

                McpToolDefinition? tool = tools.FirstOrDefault(candidate => string.Equals(candidate.Name, grant.Tool, StringComparison.Ordinal));
                if (tool is null || McpToolDigest.Of(tool) != grant.MetadataDigest || McpRegistry.RefusalOf(tool) is not null)
                {
                    _ = await host.Registry.DriftAsync(grant.Server, tools, cancellationToken).ConfigureAwait(false);
                    throw new McpException(
                        ErrorCodes.McpToolDrifted,
                        $"MCP server '{grant.Server}' no longer lists tool '{grant.Tool}' as it was approved; it waits for the owner's approval again, and nothing was called.");
                }

                sent = true;
                return await connection.Client.CallToolAsync(grant.Tool, arguments, definition.Life.TimingOf(grant.Tool), cancellationToken).ConfigureAwait(false);
            }, cancellationToken).ConfigureAwait(false);
            return result.Error is { } error
                ? new McpCallResponse("{}", IsError: true, result.Response, error.Code, error.Message)
                : new McpCallResponse(result.Result.GetRawText(), result.IsError, result.Response);
        }
        catch (Ag1Exception refused) when (!sent && refused is not ToolException)
        {
            throw new ToolException(refused.Code, refused.Message, refused);
        }
    }

    /// <summary>Ends the live server <paramref name="server"/> of this session, if it has one; it may be started again.</summary>
    public async Task EndServerAsync(string server)
    {
        if (_servers.TryGetValue(server, out McpLiveServer? live))
        {
            await live.EndAsync().ConfigureAwait(false);
        }
    }

    /// <summary>Ends every live server of this session; each may be started again.</summary>
    public async Task EndAllAsync()
    {
        foreach (McpLiveServer live in _servers.Values)
        {
            await live.EndAsync().ConfigureAwait(false);
        }
    }

    /// <summary>Ends every live server of this session, and lets none start again.</summary>
    public async ValueTask DisposeAsync()
    {
        lock (_gate)
        {
            _closed = true;
        }

        foreach (McpLiveServer live in _servers.Values)
        {
            await live.DisposeAsync().ConfigureAwait(false);
        }
    }

    /// <summary>What a search names a stdio server registered for the network tier by (audit 2026-12-02 T5).</summary>
    internal const string NetworkTier = "it is registered for the network tier (T3), which no stdio server can have; the owner registers it again in T1 or T2, or reaches a networked server over HTTP";

    private static ContainmentTier TierOf(McpServerRow row)
    {
        try
        {
            return McpDefinitionReader.Parse(row.Definition) is McpStdioDefinition stdio ? stdio.Tier : ContainmentTier.None;
        }
        catch (FormatException)
        {
            return ContainmentTier.None;
        }
    }

    private static McpServerListing Listing(string server, ContainmentTier tier, IReadOnlyList<McpListedTool> listed, bool cached)
    {
        var tools = new List<McpCallableTool>();
        int awaiting = 0;
        int refused = 0;
        foreach (McpListedTool tool in listed)
        {
            switch (tool)
            {
                case { State: McpToolState.Refused }:
                    refused++;
                    break;
                case { State: McpToolState.Approved, Approval: { } approval }:
                    if (!string.Equals(approval.Permission, McpTrustWords.Deny, StringComparison.Ordinal))
                    {
                        tools.Add(new McpCallableTool(tool.Definition.Name, tool.Definition.Description, Compact(tool.Definition.InputSchema), approval.Permission, approval.Effect));
                    }

                    break;
                default:
                    awaiting++;
                    break;
            }
        }

        return new McpServerListing(server, tier, tools, awaiting, Refused: refused, Cached: cached);
    }

    /// <summary>A schema as one line of compact JSON: the server's own line breaks and spacing are not carried into what the model reads.</summary>
    private static string Compact(System.Text.Json.JsonElement schema)
    {
        var buffer = new System.Buffers.ArrayBufferWriter<byte>();
        using (var writer = new System.Text.Json.Utf8JsonWriter(buffer))
        {
            schema.WriteTo(writer);
        }

        return Encoding.UTF8.GetString(buffer.WrittenSpan);
    }

    private McpLiveServer Live(string server, WorkspaceId workspaceId)
    {
        WorkspaceId workspace;
        lock (_gate)
        {
            if (_closed)
            {
                throw new McpException(ErrorCodes.McpServerUnavailable, $"MCP server '{server}' is not started: its session has ended.");
            }

            workspace = _workspace ??= workspaceId;
        }

        return _servers.GetOrAdd(server, name => new McpLiveServer(name, host.Registry, host.Connector, host.Cache, workspace, sessionId));
    }

    /// <summary>One server's catalog, read for the search on its live server; a server that cannot be read is answered with why.</summary>
    private async Task<McpServerListing> ReadAsync(McpServerRow row, WorkspaceId workspaceId, CancellationToken cancellationToken)
    {
        ContainmentTier tier = TierOf(row);
        if (tier == ContainmentTier.WriteNet)
        {
            return new McpServerListing(row.Name, tier, [], 0, NetworkTier);
        }

        IReadOnlyList<McpListedTool> listed;
        try
        {
            IReadOnlyList<McpToolDefinition> tools = await Live(row.Name, workspaceId).UseAsync((_, _, tools) => Task.FromResult(tools), cancellationToken).ConfigureAwait(false);
            listed = await host.Registry.DriftAsync(row.Name, tools, cancellationToken).ConfigureAwait(false);
        }
        catch (Ag1Exception failed)
        {
            return new McpServerListing(row.Name, tier, [], 0, new StringBuilder("it could not be read: ").Append(failed.Code.Value).Append(' ').Append(failed.Message).ToString());
        }

        return Listing(row.Name, tier, listed, cached: false);
    }
}
