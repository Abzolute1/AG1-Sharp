namespace Ag1.Host.Mcp.Catalog;

/// <summary>What the last line of a catalog cache file says, and the file as it was when that was read.</summary>
/// <param name="Source">Where its records were read.</param>
/// <param name="FetchedAt">When.</param>
/// <param name="ETag">The registry's <c>ETag</c> of the first page; null for none.</param>
/// <param name="Length">The file's length in bytes.</param>
/// <param name="Written">When the file was last written, UTC.</param>
internal sealed record CatalogFileMeta(string Source, DateTimeOffset FetchedAt, string? ETag, long Length, DateTime Written);
