using System.Globalization;
using System.Text;
using Ag1.Contracts.Ipc;
using Ag1.ToolHost.Execution;
using Ag1.Tools.Arguments;
using Ag1.Tools.Data;

namespace Ag1.ToolHost.Tools.Web;

/// <summary>
/// The searches <c>web_search</c> asks (2026-12-03), each one request or two through the Host's egress, each answering how it ended:
/// DuckDuckGo's HTML page then its lite one (a form POST, as a browser sends it), Bing's web and news feeds, and Brave's and Tavily's
/// APIs with the key the Host adds. The user's region and the call's recency go with each as that search names them.
/// </summary>
internal static class SearchEngines
{
    /// <summary>The most bytes of a results page read.</summary>
    public const int MaxPageBytes = 1_000_000;

    /// <summary>How one search ended: its status, its results and the endpoint that gave them.</summary>
    internal sealed record Answer(string Status, List<WebResult> Results, string Endpoint);

    /// <summary>DuckDuckGo's HTML page, then its lite one when the first gives no page that can be read or no results.</summary>
    public static async Task<Answer> DuckDuckGoAsync(ToolContext context, string query, string? region, string? recency, CancellationToken cancellationToken)
    {
        var form = new StringBuilder("q=").Append(Uri.EscapeDataString(query)).Append("&b=");
        if (region is { Length: > 0 })
        {
            form.Append("&kl=").Append(Uri.EscapeDataString(region));
        }

        if (recency is { Length: > 0 })
        {
            form.Append("&df=").Append(recency[0]);
        }

        byte[] body = Encoding.ASCII.GetBytes(form.ToString());
        EgressHeaderBody[] headers = [new("Content-Type", "application/x-www-form-urlencoded"), new("Accept", "text/html"), .. Language(region)];
        string status = WebSearchStatus.Unavailable;
        foreach (string endpoint in (string[])[WebSearchProviders.DuckDuckGoHtml, WebSearchProviders.DuckDuckGoLite])
        {
            // DuckDuckGo refuses with 202 and an empty page as well as with 403 or 429 (measured 2026-12-13): each is a block, skipped for a while.
            (EgressFetchResultBody result, byte[] page) = await WebEgress.FetchAsync(context, "POST", endpoint, headers, MaxPageBytes, body, cancellationToken).ConfigureAwait(false);
            if (result.Status is 202 or 403 or 429)
            {
                return new Answer(WebSearchStatus.Blocked, [], endpoint);
            }

            if (result.Status != 200)
            {
                continue;
            }

            (SearchPageKind kind, List<WebResult> results) = DuckDuckGoPage.Read(WebEgress.Text(page, WebEgress.Header(result, "Content-Type")));
            switch (kind)
            {
                case SearchPageKind.Blocked:
                    return new Answer(WebSearchStatus.Blocked, [], endpoint);
                case SearchPageKind.Results:
                    return new Answer(WebSearchStatus.Results, results, endpoint);
                case SearchPageKind.Empty:
                    status = WebSearchStatus.Empty;
                    break;
            }
        }

        return new Answer(status, [], string.Empty);
    }

    /// <summary>Bing's web results, or with <paramref name="news"/> its news results, each with its date and publisher, newest first.</summary>
    public static async Task<Answer> BingAsync(ToolContext context, string query, string? region, bool news, CancellationToken cancellationToken)
    {
        string endpoint = news ? WebSearchProviders.BingNews : WebSearchProviders.BingWeb;
        string market = Market(region) is { } chosen ? "&mkt=" + chosen + "&setlang=" + chosen : "&mkt=en-US&setlang=en-US";
        string address = endpoint + "?format=rss&q=" + Uri.EscapeDataString(query) + market;
        (EgressFetchResultBody result, byte[] page) = await WebEgress.FetchAsync(context, "GET", address, [new("Accept", "application/rss+xml, text/xml"), .. Language(region)], MaxPageBytes, null, cancellationToken).ConfigureAwait(false);
        if (result.Status is 403 or 429)
        {
            return new Answer(WebSearchStatus.Blocked, [], endpoint);
        }

        if (result.Status != 200)
        {
            return new Answer(WebSearchStatus.Unavailable, [], endpoint);
        }

        (bool feed, List<WebResult> results) = BingFeed.Read(WebEgress.Text(page, WebEgress.Header(result, "Content-Type")));
        if (news)
        {
            results = [.. results.OrderByDescending(static item => item.Published ?? string.Empty, StringComparer.Ordinal)];
        }

        return new Answer(!feed ? WebSearchStatus.Unavailable : results.Count > 0 ? WebSearchStatus.Results : WebSearchStatus.Empty, results, endpoint);
    }

    /// <summary>Brave's API; the Host adds the user's key, and without one Brave refuses and this search is unavailable.</summary>
    public static async Task<Answer> BraveAsync(ToolContext context, string query, string? region, string? recency, CancellationToken cancellationToken)
    {
        var address = new StringBuilder(WebSearchProviders.BraveApi).Append("?q=").Append(Uri.EscapeDataString(query)).Append("&count=20");
        if (recency is { Length: > 0 })
        {
            address.Append("&freshness=p").Append(recency[0]);
        }

        if (region is { Length: > 0 } && region.Split('-') is [{ Length: 2 } country, { Length: 2 } language] && country is not "wt")
        {
            address.Append("&country=").Append(country is "uk" ? "gb" : country).Append("&search_lang=").Append(language);
        }

        (EgressFetchResultBody result, byte[] page) = await WebEgress.FetchAsync(context, "GET", address.ToString(), [new("Accept", "application/json")], MaxPageBytes, null, cancellationToken).ConfigureAwait(false);
        List<WebResult>? results = result.Status == 200 ? BraveResults.Read(page) : null;
        return results is null ? new Answer(WebSearchStatus.Unavailable, [], WebSearchProviders.BraveApi)
            : new Answer(results.Count > 0 ? WebSearchStatus.Results : WebSearchStatus.Empty, results, WebSearchProviders.BraveApi);
    }

    /// <summary>
    /// Tavily's API, a JSON POST with its news topic when <paramref name="news"/>; the Host adds the user's key, and without one Tavily
    /// refuses and this search is unavailable.
    /// </summary>
    public static async Task<Answer> TavilyAsync(ToolContext context, string query, bool news, string? recency, CancellationToken cancellationToken)
    {
        EgressHeaderBody[] headers = [new("Content-Type", "application/json"), new("Accept", "application/json")];
        (EgressFetchResultBody result, byte[] page) = await WebEgress.FetchAsync(context, "POST", WebSearchProviders.TavilyApi, headers, MaxPageBytes, TavilyResults.Request(query, news, recency), cancellationToken).ConfigureAwait(false);
        List<WebResult>? results = result.Status == 200 ? TavilyResults.Read(page) : null;
        return results is null ? new Answer(WebSearchStatus.Unavailable, [], WebSearchProviders.TavilyApi)
            : new Answer(results.Count > 0 ? WebSearchStatus.Results : WebSearchStatus.Empty, results, WebSearchProviders.TavilyApi);
    }

    /// <summary>
    /// Bing's market for a region as DuckDuckGo names it (<c>us-en</c> is <c>en-US</c>, <c>uk-en</c> is <c>en-GB</c>); null for none
    /// or for the whole world (<c>wt-wt</c>).
    /// </summary>
    internal static string? Market(string? region) =>
        region is { Length: 5 } && region.Split('-') is [{ Length: 2 } country, { Length: 2 } language] && country is not "wt"
            ? string.Create(CultureInfo.InvariantCulture, $"{language}-{(country is "uk" ? "GB" : country.ToUpperInvariant())}")
            : null;

    /// <summary>An <c>Accept-Language</c> for the region's language; none without a region.</summary>
    private static EgressHeaderBody[] Language(string? region) =>
        Market(region) is { } market ? [new("Accept-Language", market + ", " + market[..2] + ";q=0.9, en;q=0.5")] : [];
}
