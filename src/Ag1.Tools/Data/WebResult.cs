using System.Text.Json.Serialization;

namespace Ag1.Tools.Data;

/// <summary>One result of a web search, in the search engine's order. Its text is the web's, never trusted.</summary>
/// <param name="Title">The result's title.</param>
/// <param name="Address">The page's URL.</param>
/// <param name="Snippet">The engine's excerpt of the page, possibly empty.</param>
/// <param name="Published">When the page was published, as <c>yyyy-MM-dd</c>, when the engine said; null otherwise.</param>
/// <param name="Publisher">Who published it, such as a news site's name, when the engine said; null otherwise.</param>
public sealed record WebResult(string Title, [property: JsonPropertyName("url")] string Address, string Snippet, string? Published = null, string? Publisher = null);
