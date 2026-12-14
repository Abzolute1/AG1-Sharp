using Ag1.Domain.Secrets;
using Ag1.Mcp.Client;
using Ag1.Mcp.Transport;
using Ag1.Mcp.Wire;

namespace Ag1.Host.Mcp;

/// <summary>
/// One HTTP session with a server (audit 2026-12-02 T13): initialized once, its session id sent back on every request, ended with a
/// <c>DELETE</c> when the session that kept it ends or it is let go.
/// </summary>
internal sealed class McpHttpConnection(McpClient client, McpHttpTransport transport) : McpConnection
{
    private static readonly TimeSpan EndBound = TimeSpan.FromSeconds(5);

    private McpServerInfo? _info;
    private int _ended;

    /// <inheritdoc/>
    public override McpClient Client => client;

    /// <inheritdoc/>
    public override McpServerInfo? Info => _info;

    /// <inheritdoc/>
    public override int? Pid => null;

    /// <inheritdoc/>
    public override bool IsSound => Volatile.Read(ref _ended) == 0 && !client.IsBroken;

    /// <summary>The session id the server gave, or null.</summary>
    public string? Session => transport.Session;

    /// <summary>Whether the server ended the session itself (HTTP 404): the next use begins a new one, and no failure is counted.</summary>
    public bool SessionEnded => transport.SessionEnded;

    /// <summary>The handshake, which opens the HTTP session.</summary>
    public async Task InitializeAsync(CancellationToken cancellationToken) => _info = await client.InitializeAsync(cancellationToken).ConfigureAwait(false);

    /// <inheritdoc/>
    public override string StderrText(Redactor redactor) => string.Empty;

    /// <inheritdoc/>
    public override async ValueTask DisposeAsync()
    {
        if (Interlocked.Exchange(ref _ended, 1) == 1)
        {
            return;
        }

        // A bound of real time: a server that does not answer the DELETE cannot hold the end of a session.
        using var bound = new CancellationTokenSource(EndBound, TimeProvider.System);
        await transport.EndAsync(bound.Token).ConfigureAwait(false);
    }
}
