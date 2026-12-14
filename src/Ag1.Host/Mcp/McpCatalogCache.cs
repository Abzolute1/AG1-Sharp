using System.Collections.Concurrent;
using Ag1.Domain.Primitives;
using Ag1.Mcp.Wire;

namespace Ag1.Host.Mcp;

/// <summary>
/// The last catalog each registered server listed in this Host, by its name and identity digest (audit 2026-12-02 T3): what
/// <c>mcp_search</c> without a server's name answers from, so that it never starts the servers one after another. A server
/// registered again has another identity, and so no catalog here until it lists one. How each tool stands is read from the
/// journal at each search, never kept here.
/// </summary>
internal sealed class McpCatalogCache
{
    private readonly ConcurrentDictionary<(string Server, Sha256Digest Identity), IReadOnlyList<McpToolDefinition>> _catalogs = new();

    /// <summary>Keeps what <paramref name="server"/> under <paramref name="identity"/> listed now.</summary>
    public void Keep(string server, Sha256Digest identity, IReadOnlyList<McpToolDefinition> tools) => _catalogs[(server, identity)] = tools;

    /// <summary>What <paramref name="server"/> under <paramref name="identity"/> listed last, or null when it never did here.</summary>
    public IReadOnlyList<McpToolDefinition>? Find(string server, Sha256Digest identity) => _catalogs.GetValueOrDefault((server, identity));

    /// <summary>Forgets every catalog of <paramref name="server"/>.</summary>
    public void Forget(string server)
    {
        foreach ((string Server, Sha256Digest Identity) key in _catalogs.Keys.Where(key => string.Equals(key.Server, server, StringComparison.Ordinal)))
        {
            _ = _catalogs.TryRemove(key, out _);
        }
    }
}
