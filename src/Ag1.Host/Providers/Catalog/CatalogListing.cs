namespace Ag1.Host.Providers.Catalog;

/// <summary>
/// A provider's models endpoint and where its answer holds each fact, as dotted member paths; null where it is unknown.
/// </summary>
/// <param name="Path">The path under the base URL, read with GET.</param>
/// <param name="ValidatesKey">Whether a good answer proves the key: the endpoint refuses a bad one.</param>
/// <param name="CheckPath">A free endpoint that checks the key, when the list does not (OpenRouter's <c>/key</c>); null for the list itself.</param>
/// <param name="List">The array of models; null when its shape is unknown, and the key is then only checked.</param>
/// <param name="Id">A model's id within an element.</param>
/// <param name="DisplayName">Its name for a person.</param>
/// <param name="ContextWindow">Its context window in tokens.</param>
/// <param name="MaxOutputTokens">Its output limit in tokens.</param>
/// <param name="Levels">Its reasoning levels.</param>
/// <param name="LevelsShape"><c>array</c> (strings) or <c>supportedFlags</c> (an object of levels, each with <c>supported</c>).</param>
/// <param name="DefaultLevel">Its default reasoning level.</param>
/// <param name="HasMore">A top-level boolean that says the answer is one page of more.</param>
internal sealed record CatalogListing(
    string Path,
    bool ValidatesKey,
    string? CheckPath = null,
    string? List = null,
    string? Id = null,
    string? DisplayName = null,
    string? ContextWindow = null,
    string? MaxOutputTokens = null,
    string? Levels = null,
    string? LevelsShape = null,
    string? DefaultLevel = null,
    string? HasMore = null);
