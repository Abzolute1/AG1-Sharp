namespace Ag1.Tools.Arguments;

/// <summary>The arguments of <c>web_search</c> (plan revision 76, C21; providers and recency of 2026-12-03).</summary>
/// <param name="Query">What to search for.</param>
/// <param name="MaxResults">How many results to return, 1 to 8; 5 when absent.</param>
/// <param name="Recency">How recent the pages must be: <c>day</c>, <c>week</c>, <c>month</c> or <c>year</c>; any age when absent.</param>
/// <param name="Provider">
/// The search the user chose in Settings, added by the Host and never by the model (the model's schema has no such member):
/// <see cref="WebSearchProviders"/>; <c>auto</c> when absent.
/// </param>
/// <param name="Region">The region and language the user chose, as DuckDuckGo names it (such as <c>us-en</c>), added by the Host; none when absent.</param>
public sealed record WebSearchArguments(string Query, int? MaxResults = null, string? Recency = null, string? Provider = null, string? Region = null);
