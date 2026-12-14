namespace Ag1.Host.Providers.Catalog;

/// <summary>One fact a local server gives: GET <see cref="Path"/>, then a dotted path within the answer.</summary>
/// <param name="Path">The endpoint.</param>
/// <param name="Field">The member, within each element of <see cref="List"/> or within the answer.</param>
/// <param name="List">The array to look in; null for the answer itself.</param>
/// <param name="Match">With <see cref="List"/>, for a fact of one model: the element's member that names the model.</param>
internal sealed record CatalogLookup(string Path, string Field, string? List = null, string? Match = null);
