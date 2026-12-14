using System.Globalization;
using Ag1.Domain.Errors;
using Ag1.Domain.Ids;
using Ag1.Domain.Primitives;
using Ag1.Domain.Secrets;
using Ag1.Journal.Rows;
using Ag1.Mcp;
using Ag1.Mcp.Trust;
using Ag1.Mcp.Wire;

namespace Ag1.Host.Mcp;

/// <summary>
/// One registered server as one session keeps it (audit 2026-12-02 T3, T13): started on its first use and kept, one operation at a
/// time, its catalog listed once and again only after the server announced a change. Every use first reads the server's
/// registration from the journal: one no longer enabled, or registered again, is ended before anything else. A connection that
/// broke, or a process that ended, counts as a failure and is started again at the next use, once: a second failure leaves the
/// server down for the session. Unused for its registration's idle time, it is ended; it is ended too when the session ends, when
/// the owner revokes or changes it, when the session's workspace is revoked, and when the policy changes.
/// </summary>
internal sealed class McpLiveServer(string name, McpRegistry registry, McpConnector connector, McpCatalogCache cache, WorkspaceId workspaceId, SessionId sessionId) : IAsyncDisposable
{
    /// <summary>The failures after which a server is not started again in the session: the first is followed by one restart.</summary>
    public const int MaxFailures = 2;

    private readonly SemaphoreSlim _gate = new(1, 1);
    private readonly Lock _state = new();
    private McpConnection? _connection;
    private TaskCompletionSource _ended = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private Sha256Digest _identity;
    private IReadOnlyList<McpToolDefinition> _tools = [];
    private bool _stale = true;
    private ITimer? _idle;
    private long _generation;
    private bool _closed;
    private string _lastFailure = string.Empty;

    /// <summary>The server's name.</summary>
    public string Name => name;

    /// <summary>The workspace it is started for.</summary>
    public WorkspaceId WorkspaceId => workspaceId;

    /// <summary>How many times it failed in this session.</summary>
    public int Failures { get; private set; }

    /// <summary>How many connections it started in this session.</summary>
    public int Starts { get; private set; }

    /// <summary>Whether a connection stands now.</summary>
    public bool IsLive => Current() is { IsSound: true };

    /// <summary>The live process's id, or null.</summary>
    public int? Pid => Current()?.Pid;

    /// <summary>The revision the live connection agreed, or null.</summary>
    public string? Revision => Current()?.Info?.Revision;

    /// <summary>Completes when the connection that stands now has ended.</summary>
    public Task Ended
    {
        get
        {
            lock (_state)
            {
                return _ended.Task;
            }
        }
    }

    /// <summary>The live connection's catalog, when it stands under <paramref name="identity"/>; otherwise null.</summary>
    public IReadOnlyList<McpToolDefinition>? CachedTools(Sha256Digest identity)
    {
        lock (_state)
        {
            return _connection is { IsSound: true } && !_stale && _identity == identity ? _tools : null;
        }
    }

    /// <summary>The live server's stderr ring, redacted, for the owner.</summary>
    public string Stderr(Redactor redactor) => Current()?.StderrText(redactor) ?? string.Empty;

    /// <summary>
    /// Runs <paramref name="work"/> on the server's connection, started or restarted first as the rules allow, and its catalog
    /// listed again when it is stale. The idle time starts again when it ends.
    /// </summary>
    /// <exception cref="McpException">The server is not enabled, down for the session, or its start or listing failed.</exception>
    public async Task<T> UseAsync<T>(Func<McpConnection, McpServerDefinition, IReadOnlyList<McpToolDefinition>, Task<T>> work, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(work);
        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        McpServerDefinition? definition = null;
        try
        {
            StopIdle();
            (McpServerRow row, definition) = await registry.ServerAsync(name, cancellationToken).ConfigureAwait(false);
            McpConnection connection = await ConnectionAsync(row, definition, cancellationToken).ConfigureAwait(false);
            try
            {
                if (_stale || connection.Client.TakeListChanged())
                {
                    IReadOnlyList<McpToolDefinition> tools = await connection.Client.ListToolsAsync(cancellationToken).ConfigureAwait(false);
                    lock (_state)
                    {
                        _tools = tools;
                        _stale = false;
                    }

                    cache.Keep(name, _identity, tools);
                }

                return await work(connection, definition, _tools).ConfigureAwait(false);
            }
            catch (Exception failed) when (!connection.IsSound && failed is Ag1Exception or IOException or OperationCanceledException)
            {
                // The connection cannot be trusted after this: it ends now. The caller's own cancellation is not the server's failure,
                // nor is an HTTP session the server ended, after which the transport's rules begin a new one (audit T13).
                if (!cancellationToken.IsCancellationRequested && connection is not McpHttpConnection { SessionEnded: true })
                {
                    Fail(failed is Ag1Exception known ? known.Code.Value : "a broken connection");
                }

                await EndConnectionAsync().ConfigureAwait(false);
                throw;
            }
        }
        finally
        {
            if (definition is not null && !_closed && Current() is not null)
            {
                ArmIdle(definition.Life.Idle);
            }

            _gate.Release();
        }
    }

    /// <summary>Ends the connection now, whatever it is doing: an operation running on it fails.</summary>
    public async Task EndAsync()
    {
        StopIdle();
        await EndConnectionAsync().ConfigureAwait(false);
    }

    /// <summary>Ends the connection and lets no other start: the session ended. An operation running on it fails first.</summary>
    public async ValueTask DisposeAsync()
    {
        lock (_state)
        {
            _closed = true;
        }

        await EndAsync().ConfigureAwait(false);
        await _gate.WaitAsync(CancellationToken.None).ConfigureAwait(false);
        _gate.Dispose();
    }

    private async Task<McpConnection> ConnectionAsync(McpServerRow row, McpServerDefinition definition, CancellationToken cancellationToken)
    {
        if (_closed)
        {
            throw new McpException(ErrorCodes.McpServerUnavailable, $"MCP server '{name}' is not started again: its session has ended.");
        }

        if (Current() is { } standing && (!standing.IsSound || _identity != row.IdentityDigest))
        {
            // Registered again: what stands was approved as something else. Ended while unused: a failure.
            if (_identity == row.IdentityDigest)
            {
                Fail("its process ended or its connection broke while it was unused");
            }

            await EndConnectionAsync().ConfigureAwait(false);
        }

        if (Current() is { } live)
        {
            return live;
        }

        if (Failures >= MaxFailures)
        {
            throw new McpException(
                ErrorCodes.McpServerDown,
                string.Create(CultureInfo.InvariantCulture, $"MCP server '{name}' failed {Failures} times in this session (the last: {_lastFailure}); it is not started again until the session ends. The owner can try it with: ag1s mcp test {name}"));
        }

        McpConnection started;
        try
        {
            started = await connector.ConnectAsync(definition, workspaceId, sessionId, cancellationToken).ConfigureAwait(false);
        }
        catch (Ag1Exception failed) when (!cancellationToken.IsCancellationRequested)
        {
            Fail(failed.Code.Value);
            throw;
        }

        lock (_state)
        {
            _connection = started;
            _identity = row.IdentityDigest;
            _stale = true;
            _ended = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            Starts++;
        }

        registry.Notify(name, Contracts.Ipc.McpChanges.State);
        return started;
    }

    private McpConnection? Current()
    {
        lock (_state)
        {
            return _connection;
        }
    }

    private void Fail(string why)
    {
        lock (_state)
        {
            Failures++;
            _lastFailure = why;
        }

        registry.Notify(name, Contracts.Ipc.McpChanges.State);
    }

    private async Task EndConnectionAsync()
    {
        McpConnection? ending;
        TaskCompletionSource ended;
        lock (_state)
        {
            ending = _connection;
            ended = _ended;
            _connection = null;
            _stale = true;
        }

        if (ending is not null)
        {
            try
            {
                await ending.DisposeAsync().ConfigureAwait(false);
            }
            finally
            {
                ended.TrySetResult();
                registry.Notify(name, Contracts.Ipc.McpChanges.State);
            }
        }
    }

    private void ArmIdle(TimeSpan idle)
    {
        lock (_state)
        {
            long generation = ++_generation;
            _idle?.Dispose();
            _idle = connector.Time.CreateTimer(static state => ((Idle)state!).Fire(), new Idle(this, generation), idle, Timeout.InfiniteTimeSpan);
        }
    }

    private void StopIdle()
    {
        lock (_state)
        {
            _generation++;
            _idle?.Dispose();
            _idle = null;
        }
    }

    /// <summary>Ends the connection when it has been unused since <paramref name="generation"/>'s idle time began.</summary>
    private async Task EndIdleAsync(long generation)
    {
        lock (_state)
        {
            if (_closed || generation != _generation)
            {
                return;
            }
        }

        await _gate.WaitAsync(CancellationToken.None).ConfigureAwait(false);
        try
        {
            bool unused;
            lock (_state)
            {
                unused = generation == _generation;
            }

            if (unused)
            {
                await EndConnectionAsync().ConfigureAwait(false);
            }
        }
        catch (Exception ending) when (ending is IOException or ObjectDisposedException or Ag1Exception)
        {
            // The process tree is ended by its job whatever its pipes say.
        }
        finally
        {
            _gate.Release();
        }
    }

    /// <summary>A timer's state: whom to end, and the idle time it belongs to.</summary>
    private sealed class Idle(McpLiveServer server, long generation)
    {
        public void Fire() => _ = server.EndIdleAsync(generation);
    }
}
