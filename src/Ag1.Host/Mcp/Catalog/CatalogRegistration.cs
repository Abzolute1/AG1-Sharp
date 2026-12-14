using Ag1.Contracts.Ipc;

namespace Ag1.Host.Mcp.Catalog;

/// <summary>What adding an entry asks of <c>mcp.add</c>.</summary>
/// <param name="Body">The registration.</param>
/// <param name="Folder">Where its package was installed; null for an address or an image.</param>
/// <param name="Stored">The vault references stored for it, removed again if it is not added.</param>
internal sealed record CatalogRegistration(McpRegisterBody Body, string? Folder, IReadOnlyList<string> Stored)
{
    /// <summary>For a package, the access it runs in; null for an address.</summary>
    public string? Access { get; init; }
}
