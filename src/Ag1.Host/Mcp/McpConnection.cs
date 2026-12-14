using Ag1.Domain.Secrets;
using Ag1.Mcp.Client;
using Ag1.Mcp.Wire;

namespace Ag1.Host.Mcp;

/// <summary>
/// One initialized connection to a server (audit 2026-12-02 T3, T13): the client, and the contained process or the HTTP session
/// beneath it. Disposing it ends the process tree, or the HTTP session with a <c>DELETE</c>; a second disposal does nothing.
/// </summary>
internal abstract class McpConnection : IAsyncDisposable
{
    /// <summary>The client.</summary>
    public abstract McpClient Client { get; }

    /// <summary>What the server said of itself, and the revision agreed; null before the handshake.</summary>
    public abstract McpServerInfo? Info { get; }

    /// <summary>The stdio server's process id, or null over HTTP.</summary>
    public abstract int? Pid { get; }

    /// <summary>Whether it can still be used: its client not broken, its process still running.</summary>
    public abstract bool IsSound { get; }

    /// <summary>The server's stderr ring, redacted; empty over HTTP or when it wrote nothing. For the owner, never the model.</summary>
    public abstract string StderrText(Redactor redactor);

    /// <inheritdoc/>
    public abstract ValueTask DisposeAsync();
}
