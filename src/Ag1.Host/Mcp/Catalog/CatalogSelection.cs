using Ag1.Contracts.Ipc;

namespace Ag1.Host.Mcp.Catalog;

/// <summary>A page of the directory as <see cref="CatalogSearch.Select"/> chose it: its rows of the index, and what the page says besides.</summary>
/// <param name="Rows">The rows of the page, in order.</param>
/// <param name="Total">How many servers match.</param>
/// <param name="NextCursor">The next page's cursor; null on the last.</param>
/// <param name="Categories">The categories with their counts.</param>
internal sealed record CatalogSelection(IReadOnlyList<int> Rows, int Total, string? NextCursor, IReadOnlyList<McpCatalogCategoryBody> Categories);
