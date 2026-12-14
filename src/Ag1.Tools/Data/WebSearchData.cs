namespace Ag1.Tools.Data;

/// <summary>What <c>web_search</c> found (plan revision 76, C21).</summary>
/// <param name="Query">The query searched for.</param>
/// <param name="Status">One of <see cref="WebSearchStatus"/>.</param>
/// <param name="Results">The results, in the engine's order.</param>
/// <param name="Sources">The results' pages with their sites' icons, for the desktop: at most four.</param>
/// <param name="Endpoint">The endpoint that answered, for the record; empty when none did.</param>
public sealed record WebSearchData(string Query, string Status, IReadOnlyList<WebResult> Results, IReadOnlyList<WebSource> Sources, string Endpoint);
