using Ag1.Contracts.Events;
using Ag1.Domain.Containment;
using Ag1.Domain.Errors;
using Ag1.Domain.Ids;
using Ag1.Domain.Ports;
using Ag1.Domain.Primitives;
using Ag1.Security.Windows.Paths;

namespace Ag1.Host.Preview;

/// <summary>
/// The file servers of the folders whose pages are previewed (design spec P9.0, plan revision 167): one for each granted folder, started
/// the first time a session of it opens a file, kept while the Host runs, at most <see cref="MostServers"/> at once (the oldest stops first).
/// The Host hosts them, since it holds the grant and the workspace's handle, the containment rules the tools read files under.
/// </summary>
internal sealed class PreviewServers : IAsyncDisposable
{
    /// <summary>The most folders served at once.</summary>
    public const int MostServers = 8;

    private readonly IJournalReader _reader;
    private readonly IWorkspaceGrantStore _grants;
    private readonly Board.PreviewBoardMemory? _boards;
    private readonly Mockups.MockupStore? _mockups;
    private readonly SemaphoreSlim _gate = new(1, 1);
    private readonly List<(WorkspaceId Workspace, WorkspaceFileServer Server)> _servers = [];

    /// <summary>
    /// The servers of the folders <paramref name="grants"/> holds; the layouts of their boards are kept in <paramref name="boards"/>, and the
    /// sessions' mockups (2026-12-10) in <paramref name="mockups"/>.
    /// </summary>
    public PreviewServers(IJournalReader reader, IWorkspaceGrantStore grants, Board.PreviewBoardMemory? boards = null, Mockups.MockupStore? mockups = null)
    {
        _reader = reader;
        _grants = grants;
        _boards = boards;
        _mockups = mockups;
    }

    /// <summary>Where the sessions' mockups are kept (2026-12-10); null for servers without them.</summary>
    public Mockups.MockupStore? Mockups => _mockups;

    /// <summary>The server of <paramref name="session"/>'s folder, started now when it has none.</summary>
    /// <exception cref="ToolException">The session's folder is no longer granted, or cannot be opened as the one granted.</exception>
    public async Task<WorkspaceFileServer> ForAsync(SessionId session, CancellationToken cancellationToken)
    {
        WorkspaceGrant grant = await GrantOfAsync(session, cancellationToken).ConfigureAwait(false)
            ?? throw new ToolException(ErrorCodes.PreviewRefused, "This chat's folder is no longer shared with AG1 Sharp, so none of its files can be shown.");
        WorkspaceFileServer? stopped = null;
        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            if (_servers.FirstOrDefault(one => one.Workspace == grant.WorkspaceId) is { Server: { } running })
            {
                return running;
            }

            WorkspaceFileServer started = Start(grant, _boards, _mockups);
            if (_servers.Count == MostServers)
            {
                stopped = _servers[0].Server;
                _servers.RemoveAt(0);
            }

            _servers.Add((grant.WorkspaceId, started));
            return started;
        }
        finally
        {
            _gate.Release();
            if (stopped is not null)
            {
                await stopped.DisposeAsync().ConfigureAwait(false);
            }
        }
    }

    /// <summary>Stops every server.</summary>
    public async ValueTask DisposeAsync()
    {
        foreach ((_, WorkspaceFileServer server) in _servers)
        {
            await server.DisposeAsync().ConfigureAwait(false);
        }

        _servers.Clear();
        _gate.Dispose();
    }

    /// <summary>A server of the folder <paramref name="grant"/> names, opened as the one granted, which owns the folder's handle.</summary>
    private static WorkspaceFileServer Start(WorkspaceGrant grant, Board.PreviewBoardMemory? boards, Mockups.MockupStore? mockups)
    {
        WorkspaceHandle? workspace = null;
        try
        {
            workspace = WorkspaceHandle.Open(grant, new CryptoRandomSource());
            WorkspaceFileServer started = boards is null
                ? WorkspaceFileServer.Start(workspace, mockups: mockups)
                : WorkspaceFileServer.Start(workspace, folder => boards.Load(grant.WorkspaceId, folder), (folder, layout) => boards.Save(grant.WorkspaceId, folder, layout), mockups: mockups);
            workspace = null;
            return started;
        }
        catch (WorkspacePathException moved)
        {
            throw new ToolException(ErrorCodes.PreviewRefused, "This chat's folder could not be opened as the one that was shared, so none of its files can be shown.", moved);
        }
        finally
        {
            workspace?.Dispose();
        }
    }

    private async Task<WorkspaceGrant?> GrantOfAsync(SessionId session, CancellationToken cancellationToken)
    {
        IReadOnlyList<JournalEvent> first = await _reader.ReadStreamAsync(StreamId.ForSession(session), default, 1, cancellationToken).ConfigureAwait(false);
        return first is [{ } created] && EventRegistry.Decode(created.Type, created.SchemaVersion, created.Payload.Span) is SessionCreated { WorkspaceId: var workspace }
            ? await _grants.FindAsync(workspace, cancellationToken).ConfigureAwait(false)
            : null;
    }
}
