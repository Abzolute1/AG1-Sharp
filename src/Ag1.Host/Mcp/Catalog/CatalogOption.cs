using Ag1.Contracts.Ipc;

namespace Ag1.Host.Mcp.Catalog;

/// <summary>One way to connect, with what it was made from.</summary>
/// <param name="Id">Its id.</param>
/// <param name="Remote">The address, for a remote way.</param>
/// <param name="Package">The package, for a local way.</param>
/// <param name="Body">What the review pane shows of it.</param>
internal sealed record CatalogOption(string Id, CatalogRemote? Remote, CatalogPackage? Package, McpCatalogOptionBody Body);
