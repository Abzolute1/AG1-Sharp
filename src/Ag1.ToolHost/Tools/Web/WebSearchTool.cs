using System.Globalization;
using Ag1.ToolHost.Execution;
using Ag1.Tools;
using Ag1.Tools.Arguments;
using Ag1.Tools.Data;

namespace Ag1.ToolHost.Tools.Web;

/// <summary>
/// <c>web_search {query, maxResults?, recency?}</c> (plan revision 76, C21; providers of 2026-12-03). The searches go in the order the
/// user chose (<see cref="WebSearchProviders"/>): with no key DuckDuckGo first and Bing's feed when DuckDuckGo refuses, fails or finds
/// nothing; Brave or Tavily first when the user chose it and added its key. A question about something recent (a recency, or words such as "latest" or
/// "news") also asks Bing's news feed, whose dated articles lead the results, newest first, within the recency. Results are
/// deduplicated by page and at most two are kept of one site. A search that asked for a human check is never answered: it says it is
/// blocked, and that search is skipped by this tool host's later calls for five minutes while the others still answer.
/// </summary>
internal sealed class WebSearchTool : ITool
{
    /// <summary>How long a search that asked for a human check is skipped.</summary>
    public static readonly TimeSpan Cooldown = TimeSpan.FromMinutes(5);

    /// <summary>The most results of one site kept.</summary>
    public const int MaxPerSite = 2;

    private const int DefaultResults = 5;
    private const int MaxResults = 8;

    private static readonly string[] NewsWords = ["news", "latest", "today", "yesterday", "this week", "recent", "recently", "announced", "announcement", "released", "release date", "breaking", "update on"];

    private readonly Lock _gate = new();
    private readonly Dictionary<string, DateTimeOffset> _blockedUntil = new(StringComparer.Ordinal);

    public string Name => ToolNames.WebSearch;

    public async ValueTask<ToolOutcome> RunAsync(ToolContext context, ReadOnlyMemory<byte> arguments, CancellationToken cancellationToken)
    {
        WebSearchArguments call = ToolJson.ReadArguments<WebSearchArguments>(arguments.Span);
        int wanted = Math.Clamp(call.MaxResults ?? DefaultResults, 1, MaxResults);
        string? recency = WebSearchProviders.Recencies.Contains(call.Recency, StringComparer.Ordinal) ? call.Recency : null;
        WebEgress.ChannelOf(context);

        List<WebResult> news = [];
        bool blocked = false, empty = false;
        string endpoint = string.Empty;
        bool recent = recency is not null || IsAboutNews(call.Query, context.Time.GetUtcNow().Year);
        if (recent)
        {
            SearchEngines.Answer found = await AskAsync(context, "bing", () => SearchEngines.BingAsync(context, call.Query, call.Region, news: true, cancellationToken)).ConfigureAwait(false);
            news = [.. found.Results.Where(item => Within(item.Published, recency, context.Time.GetUtcNow()))];
            endpoint = news.Count > 0 ? found.Endpoint : endpoint;
        }

        List<WebResult> web = [];
        foreach (string engine in Order(call.Provider))
        {
            SearchEngines.Answer found = await AskAsync(context, engine, () => engine switch
            {
                WebSearchProviders.Brave => SearchEngines.BraveAsync(context, call.Query, call.Region, recency, cancellationToken),
                WebSearchProviders.Tavily => SearchEngines.TavilyAsync(context, call.Query, recent, recency, cancellationToken),
                WebSearchProviders.Bing => SearchEngines.BingAsync(context, call.Query, call.Region, news: false, cancellationToken),
                _ => SearchEngines.DuckDuckGoAsync(context, call.Query, call.Region, recency, cancellationToken),
            }).ConfigureAwait(false);
            blocked |= found.Status is WebSearchStatus.Blocked;
            empty |= found.Status is WebSearchStatus.Empty;
            if (found.Status is WebSearchStatus.Results)
            {
                web = found.Results;
                endpoint = endpoint.Length == 0 ? found.Endpoint : endpoint + " " + found.Endpoint;
                break;
            }
        }

        List<WebResult> kept = Merge(news, web, wanted, recency is not null);
        if (kept.Count == 0)
        {
            string status = empty ? WebSearchStatus.Empty : blocked ? WebSearchStatus.Blocked : WebSearchStatus.Unavailable;
            return ToolOutcome.Read(new WebSearchData(call.Query, status, [], [], string.Empty));
        }

        List<WebSource> sources = WebEgress.Sources([.. kept.Select(static result => (result.Address, result.Title))]);
        return ToolOutcome.Read(new WebSearchData(call.Query, WebSearchStatus.Results, kept, sources, endpoint));
    }

    /// <summary>The searches, in the order of the user's choice.</summary>
    internal static string[] Order(string? provider) => provider switch
    {
        WebSearchProviders.Brave => [WebSearchProviders.Brave, WebSearchProviders.DuckDuckGo, WebSearchProviders.Bing],
        WebSearchProviders.Tavily => [WebSearchProviders.Tavily, WebSearchProviders.DuckDuckGo, WebSearchProviders.Bing],
        WebSearchProviders.Bing => [WebSearchProviders.Bing, WebSearchProviders.DuckDuckGo],
        _ => [WebSearchProviders.DuckDuckGo, WebSearchProviders.Bing],
    };

    /// <summary>Whether a query asks about something recent, so that dated news is searched as well.</summary>
    internal static bool IsAboutNews(string query, int year)
    {
        string text = " " + string.Concat(query.ToLowerInvariant().Select(static c => char.IsLetterOrDigit(c) ? c : ' ')) + " ";
        return NewsWords.Any(word => text.Contains(" " + word + " ", StringComparison.Ordinal))
            || text.Contains(" " + year.ToString(CultureInfo.InvariantCulture) + " ", StringComparison.Ordinal);
    }

    /// <summary>
    /// News first (newest first; up to all of them when a recency was asked for, else up to half), then the web's results, one page
    /// once, at most <see cref="MaxPerSite"/> of one site.
    /// </summary>
    internal static List<WebResult> Merge(IReadOnlyList<WebResult> news, IReadOnlyList<WebResult> web, int wanted, bool recent)
    {
        var kept = new List<WebResult>();
        var seen = new HashSet<string>(StringComparer.Ordinal);
        var perSite = new Dictionary<string, int>(StringComparer.Ordinal);
        int newsShare = recent ? wanted : (wanted + 1) / 2;
        foreach (WebResult result in news.Take(newsShare).Concat(web).Concat(news.Skip(newsShare)))
        {
            string site = WebEgress.HostOf(result.Address);
            if (kept.Count == wanted || !seen.Add(DuckDuckGoPage.Canonical(result.Address)) || perSite.GetValueOrDefault(site) >= MaxPerSite)
            {
                continue;
            }

            perSite[site] = perSite.GetValueOrDefault(site) + 1;
            kept.Add(result);
        }

        return kept;
    }

    /// <summary>Whether a page of <paramref name="published"/> is within <paramref name="recency"/>; any page is without one, and one with no date is not with one.</summary>
    internal static bool Within(string? published, string? recency, DateTimeOffset now)
    {
        if (recency is null)
        {
            return true;
        }

        if (!DateTimeOffset.TryParseExact(published, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out DateTimeOffset day))
        {
            return false;
        }

        TimeSpan window = recency switch { "day" => TimeSpan.FromDays(2), "week" => TimeSpan.FromDays(8), "month" => TimeSpan.FromDays(32), _ => TimeSpan.FromDays(367) };
        return now - day <= window;
    }

    /// <summary>Asks one search unless it is cooling down after a block, and starts its cooldown when it asked for a human check.</summary>
    private async Task<SearchEngines.Answer> AskAsync(ToolContext context, string engine, Func<Task<SearchEngines.Answer>> ask)
    {
        lock (_gate)
        {
            if (context.Time.GetUtcNow() < _blockedUntil.GetValueOrDefault(engine, DateTimeOffset.MinValue))
            {
                return new SearchEngines.Answer(WebSearchStatus.Blocked, [], string.Empty);
            }
        }

        SearchEngines.Answer answer = await ask().ConfigureAwait(false);
        if (answer.Status is WebSearchStatus.Blocked)
        {
            lock (_gate)
            {
                _blockedUntil[engine] = context.Time.GetUtcNow() + Cooldown;
            }
        }

        return answer;
    }
}
