using System.Text;
using Ag1.Contracts.Ipc;
using Ag1.Domain.Tools;
using Ag1.ToolHost.Execution;
using Ag1.ToolHost.Tests.Support;
using Ag1.ToolHost.Tools.Web;
using Ag1.Tools;
using Ag1.Tools.Data;
using Microsoft.Extensions.Time.Testing;

namespace Ag1.ToolHost.Tests.Tools.Web;

/// <summary>
/// The searches of <c>web_search</c> on real pages saved on 2026-12-03 (<see cref="SavedPages"/>): DuckDuckGo's HTML and lite results
/// and its human check, Bing's web and news feeds, Brave's API; the order of the user's choice, the fallback when one refuses, news
/// with dates first for a question about something recent, the region and recency each search is sent.
/// </summary>
public sealed class SearchProviderTests : IDisposable
{
    private const string BraveJson = """
        {"type":"search","web":{"results":[
          {"title":"Qwen 4 <strong>released</strong>","url":"https://qwen.example.org/blog/qwen4","description":"The <strong>Qwen</strong> team released Qwen 4.","page_age":"2026-11-28T10:00:00"},
          {"title":"Another","url":"https://news.example.net/qwen","description":"","extra_snippets":["An extra snippet."]}]}}
        """;

    private readonly ToolBench _bench = new();
    private readonly FakeTimeProvider _time = new(new DateTimeOffset(2026, 12, 3, 12, 0, 0, TimeSpan.Zero));

    public void Dispose() => _bench.Dispose();

    [Fact]
    public void DuckDuckGo_s_html_and_lite_pages_of_today_read_as_ten_results_each_with_snippets_and_no_link_of_its_own()
    {
        (SearchPageKind html, List<WebResult> fromHtml) = DuckDuckGoPage.Read(SavedPages.Text("duckduckgo-html.html"));
        (SearchPageKind lite, List<WebResult> fromLite) = DuckDuckGoPage.Read(SavedPages.Text("duckduckgo-lite.html"));

        Assert.Equal((SearchPageKind.Results, 10, SearchPageKind.Results, 10), (html, fromHtml.Count, lite, fromLite.Count));
        Assert.StartsWith("https://www.yottalabs.ai/post/qwen-4-27b", fromHtml[0].Address, StringComparison.Ordinal);
        Assert.StartsWith("Qwen 4 27B: Release Date, What's Confirmed", fromHtml[0].Title, StringComparison.Ordinal);
        Assert.Equal("https://best-ai.news/ai-models/qwen", fromLite[0].Address);
        Assert.All(fromHtml.Concat(fromLite), static result => Assert.DoesNotContain("duckduckgo.com", result.Address, StringComparison.Ordinal));
        Assert.True(fromHtml.Count(static result => result.Snippet.Length > 40) >= 8);
        Assert.Contains("latest AI news stories about Qwen", fromLite[0].Snippet, StringComparison.Ordinal);
    }

    [Fact]
    public void DuckDuckGo_s_human_check_is_blocked()
    {
        Assert.Equal(SearchPageKind.Blocked, DuckDuckGoPage.Read(SavedPages.Text("duckduckgo-challenge.html")).Kind);
    }

    [Fact]
    public void Bing_s_feeds_read_with_their_dates_publishers_and_the_articles_behind_its_news_links()
    {
        (bool webFeed, List<WebResult> web) = BingFeed.Read(SavedPages.Text("bing-web.rss"));
        (bool newsFeed, List<WebResult> news) = BingFeed.Read(SavedPages.Text("bing-news.rss"));
        (bool notFeed, _) = BingFeed.Read(SavedPages.Text("cloudflare-challenge.html"));

        Assert.Equal((true, 10, true, 9, false), (webFeed, web.Count, newsFeed, news.Count, notFeed));
        Assert.StartsWith("https://www.yottalabs.ai/post/qwen-4-27b", web[0].Address, StringComparison.Ordinal);
        WebResult first = news[0];
        Assert.Equal(("Qwen 4-Max Cuts Input Price To $1.50 Per Million Tokens", "https://thecurrencyanalytics.com/altcoins/alibaba-qwen-4-max-1-50-input-costs-311544", "2026-11-29", "The Currency Analytics"), (first.Title, first.Address, first.Published, first.Publisher));
        Assert.All(news, static item => Assert.DoesNotContain("bing.com", item.Address, StringComparison.Ordinal));
        Assert.All(news, static item => Assert.NotNull(item.Published));
    }

    [Fact]
    public async Task A_question_about_news_puts_dated_articles_first_then_the_web_one_page_once_and_says_their_dates()
    {
        var egress = new SavedPages.Egress(static request => request.Target switch
        {
            _ when request.Target.StartsWith("https://www.bing.com/news/search", StringComparison.Ordinal) => SavedPages.Answer(200, SavedPages.Bytes("bing-news.rss"), "application/rss+xml; charset=utf-8"),
            "https://html.duckduckgo.com/html/" => SavedPages.Answer(200, SavedPages.Bytes("duckduckgo-html.html"), "text/html; charset=utf-8"),
            _ => SavedPages.Answer(404, []),
        });

        ToolRun run = await _bench.RunWebAsync(ToolNames.WebSearch, """{"query":"latest Qwen 4 news","maxResults":6}""", egress, _time);

        WebSearchData data = run.Data<WebSearchData>();
        Assert.Equal((WebSearchStatus.Results, 6, 6), (data.Status, data.Results.Count, data.Sources.Count));
        Assert.All(data.Results.Take(3), static result => Assert.NotNull(result.Published));
        Assert.Equal("2026-12-02", data.Results[0].Published);
        Assert.Contains(data.Results.Skip(3), static result => result.Address.Contains("yottalabs", StringComparison.Ordinal));
        Assert.Equal(data.Results.Count, data.Results.Select(static result => DuckDuckGoPage.Canonical(result.Address)).Distinct(StringComparer.Ordinal).Count());
        Assert.Contains("(2026-11-29, The Currency Analytics)", run.Text, StringComparison.Ordinal);
        Assert.StartsWith("https://www.bing.com/news/search?format=rss&q=latest%20Qwen%204%20news&mkt=en-US", egress.Requests[0].Target, StringComparison.Ordinal);
        Assert.Equal(("POST", "https://html.duckduckgo.com/html/"), (egress.Requests[1].Method, egress.Requests[1].Target));
    }

    [Fact]
    public async Task When_DuckDuckGo_asks_for_a_human_check_Bing_answers_and_DuckDuckGo_is_skipped_for_five_minutes()
    {
        var egress = new SavedPages.Egress(static request => request.Target.Contains("duckduckgo", StringComparison.Ordinal)
            ? SavedPages.Answer(200, SavedPages.Bytes("duckduckgo-challenge.html"), "text/html")
            : SavedPages.Answer(200, SavedPages.Bytes("bing-web.rss"), "text/xml"));
        ToolRunner runner = _bench.WebRunner(_time);

        ToolRun first = await _bench.RunWebAsync(ToolNames.WebSearch, """{"query":"qwen 4 benchmarks"}""", egress, _time, runner);
        ToolRun second = await _bench.RunWebAsync(ToolNames.WebSearch, """{"query":"qwen 4 context window"}""", egress, _time, runner);
        _time.Advance(TimeSpan.FromMinutes(5.1));
        await _bench.RunWebAsync(ToolNames.WebSearch, """{"query":"qwen 4 license"}""", egress, _time, runner);

        Assert.Equal((WebSearchStatus.Results, 5), (first.Data<WebSearchData>().Status, first.Data<WebSearchData>().Results.Count));
        Assert.Contains("https://www.bing.com/search", first.Data<WebSearchData>().Endpoint, StringComparison.Ordinal);
        Assert.Equal(WebSearchStatus.Results, second.Data<WebSearchData>().Status);
        Assert.Equal(
            ["html.duckduckgo.com", "www.bing.com", "www.bing.com", "html.duckduckgo.com", "www.bing.com"],
            egress.Requests.Select(static request => new Uri(request.Target).Host), StringComparer.Ordinal);
    }

    [Fact]
    public async Task DuckDuckGo_s_202_refusal_is_a_block_Bing_answers_and_DuckDuckGo_is_skipped_for_five_minutes()
    {
        var egress = new SavedPages.Egress(static request => request.Target.Contains("duckduckgo", StringComparison.Ordinal)
            ? SavedPages.Answer(202, [], "text/html")
            : SavedPages.Answer(200, SavedPages.Bytes("bing-web.rss"), "text/xml"));
        ToolRunner runner = _bench.WebRunner(_time);

        ToolRun first = await _bench.RunWebAsync(ToolNames.WebSearch, """{"query":"qwen 4 benchmarks"}""", egress, _time, runner);
        _time.Advance(TimeSpan.FromMinutes(4.9));
        ToolRun second = await _bench.RunWebAsync(ToolNames.WebSearch, """{"query":"qwen 4 context window"}""", egress, _time, runner);
        _time.Advance(TimeSpan.FromMinutes(0.2));
        await _bench.RunWebAsync(ToolNames.WebSearch, """{"query":"qwen 4 license"}""", egress, _time, runner);

        Assert.Equal((WebSearchStatus.Results, WebSearchStatus.Results), (first.Data<WebSearchData>().Status, second.Data<WebSearchData>().Status));
        Assert.Contains("https://www.bing.com/search", first.Data<WebSearchData>().Endpoint, StringComparison.Ordinal);
        Assert.Equal(
            ["html.duckduckgo.com", "www.bing.com", "www.bing.com", "html.duckduckgo.com", "www.bing.com"],
            egress.Requests.Select(static request => new Uri(request.Target).Host), StringComparer.Ordinal);
    }

    [Fact]
    public async Task Every_search_refusing_is_blocked_and_says_it_is_the_service_and_an_unreadable_answer_is_unavailable()
    {
        var blocked = new SavedPages.Egress(static _ => SavedPages.Answer(429, []));
        var unreadable = new SavedPages.Egress(static _ => SavedPages.Answer(200, "<html><p>changed layout</p></html>"u8.ToArray(), "text/html"));

        ToolRun refused = await _bench.RunWebAsync(ToolNames.WebSearch, """{"query":"x"}""", blocked, _time);
        ToolRun changed = await _bench.RunWebAsync(ToolNames.WebSearch, """{"query":"y"}""", unreadable, _time);

        Assert.Equal(WebSearchStatus.Blocked, refused.Data<WebSearchData>().Status);
        Assert.Contains("This is the service, not a rule of this chat.", refused.Text, StringComparison.Ordinal);
        Assert.Equal(WebSearchStatus.Unavailable, changed.Data<WebSearchData>().Status);
        Assert.Contains("not a rule of this chat", changed.Text, StringComparison.Ordinal);
        Assert.DoesNotContain("AG1-", refused.Text + changed.Text, StringComparison.Ordinal);
    }

    /// <summary>
    /// The case a local model reported from the installed app (2026-12-03): "my first web search attempt was blocked by a policy, but
    /// the second one worked". It is reproduced here as it happens: DuckDuckGo asks for a human check while Bing fails once, so the first
    /// search finds nothing and says it was refused; the second, seconds later, skips DuckDuckGo and gets Bing's results. The first
    /// answer used to say the services refused and not to repeat the search for a few minutes, which read as a rule that then did not
    /// hold (row D-P8-103). It now says this is the service and not a rule of the chat, and that one more search can work, which it does.
    /// </summary>
    [Fact]
    public async Task A_first_search_a_service_refused_says_it_is_the_service_and_that_one_more_can_work_and_the_second_does()
    {
        int bing = 0;
        var egress = new SavedPages.Egress(request => request.Target.Contains("duckduckgo", StringComparison.Ordinal)
            ? SavedPages.Answer(200, SavedPages.Bytes("duckduckgo-challenge.html"), "text/html")
            : Interlocked.Increment(ref bing) == 1 ? SavedPages.Answer(503, []) : SavedPages.Answer(200, SavedPages.Bytes("bing-web.rss"), "text/xml"));
        ToolRunner runner = _bench.WebRunner(_time);

        ToolRun first = await _bench.RunWebAsync(ToolNames.WebSearch, """{"query":"qwen 4 benchmarks"}""", egress, _time, runner);
        ToolRun second = await _bench.RunWebAsync(ToolNames.WebSearch, """{"query":"qwen 4 benchmarks"}""", egress, _time, runner);

        Assert.Equal(WebSearchStatus.Blocked, first.Data<WebSearchData>().Status);
        Assert.Equal(WebSearchStatus.Results, second.Data<WebSearchData>().Status);
        Assert.Contains("not a rule of this chat", first.Text, StringComparison.Ordinal);
        Assert.Contains("one more search can work", first.Text, StringComparison.Ordinal);
        Assert.DoesNotContain("Do not repeat", first.Text, StringComparison.Ordinal);
        Assert.DoesNotContain("polic", first.Text, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task Brave_with_a_key_answers_first_and_without_one_the_keyless_searches_do()
    {
        var keyed = new SavedPages.Egress(static request => request.Target.StartsWith("https://api.search.brave.com/", StringComparison.Ordinal)
            ? SavedPages.Answer(200, Encoding.UTF8.GetBytes(BraveJson), "application/json")
            : SavedPages.Answer(404, []));
        var keyless = new SavedPages.Egress(static request => request.Target.StartsWith("https://api.search.brave.com/", StringComparison.Ordinal)
            ? SavedPages.Answer(401, "{\"error\":\"no key\"}"u8.ToArray(), "application/json")
            : SavedPages.Answer(200, SavedPages.Bytes("duckduckgo-html.html"), "text/html"));

        WebSearchData brave = (await _bench.RunWebAsync(ToolNames.WebSearch, """{"provider":"brave","query":"qwen 4 release","recency":"week","region":"no-no"}""", keyed, _time)).Data<WebSearchData>();
        WebSearchData fallback = (await _bench.RunWebAsync(ToolNames.WebSearch, """{"provider":"brave","query":"qwen 4 release"}""", keyless, _time)).Data<WebSearchData>();

        Assert.Equal([("Qwen 4 released", "The Qwen team released Qwen 4.", "2026-11-28"), ("Another", "An extra snippet.", null)], brave.Results.Select(static result => (result.Title, result.Snippet, result.Published)));
        Assert.Contains("&freshness=pw&country=no&search_lang=no", keyed.Requests.First(static request => request.Target.Contains("brave", StringComparison.Ordinal)).Target, StringComparison.Ordinal);
        Assert.DoesNotContain(keyed.Requests, static request => request.Headers.Any(static header => header.Name.Contains("Token", StringComparison.OrdinalIgnoreCase)));
        Assert.Equal((WebSearchStatus.Results, "https://html.duckduckgo.com/html/"), (fallback.Status, fallback.Endpoint));
    }

    [Fact]
    public async Task The_region_and_recency_go_to_each_search_as_it_names_them()
    {
        var egress = new SavedPages.Egress(static request => request.Target.Contains("bing.com/news", StringComparison.Ordinal)
            ? SavedPages.Answer(200, SavedPages.Bytes("bing-news.rss"), "text/xml")
            : SavedPages.Answer(200, SavedPages.Bytes("duckduckgo-html.html"), "text/html"));

        ToolRun run = await _bench.RunWebAsync(ToolNames.WebSearch, """{"query":"qwen","recency":"month","region":"uk-en"}""", egress, _time);

        Assert.Contains("&mkt=en-GB&setlang=en-GB", egress.Requests[0].Target, StringComparison.Ordinal);
        Assert.Equal("q=qwen&b=&kl=uk-en&df=m", egress.Body(1));
        Assert.Contains(egress.Requests[1].Headers, static header => header is { Name: "Accept-Language", Value: "en-GB, en;q=0.9, en;q=0.5" });
        Assert.All(run.Data<WebSearchData>().Results.Where(static result => result.Published is not null), static result => Assert.StartsWith("2026-1", result.Published, StringComparison.Ordinal));
    }

    [Theory]
    [InlineData("latest Qwen 4 news", true)]
    [InlineData("what was announced at the keynote?", true)]
    [InlineData("qwen 2026 roadmap", true)]
    [InlineData("rust ownership rules", false)]
    [InlineData("newsletter template", false)]
    public void A_question_is_about_something_recent_by_its_words_or_this_year(string query, bool expected)
    {
        Assert.Equal(expected, WebSearchTool.IsAboutNews(query, 2026));
    }

    [Fact]
    public void At_most_two_results_of_one_site_are_kept_and_a_recency_keeps_only_pages_within_it()
    {
        WebResult[] web = [new("a", "https://one.example/a", ""), new("b", "https://one.example/b", ""), new("c", "https://one.example/c", ""), new("d", "https://two.example/d", "")];
        var now = new DateTimeOffset(2026, 12, 3, 0, 0, 0, TimeSpan.Zero);

        Assert.Equal(["a", "b", "d"], WebSearchTool.Merge([], web, 5, recent: false).Select(static result => result.Title), StringComparer.Ordinal);
        Assert.True(WebSearchTool.Within("2026-11-27", "week", now));
        Assert.False(WebSearchTool.Within("2026-11-01", "week", now));
        Assert.False(WebSearchTool.Within(null, "day", now));
        Assert.True(WebSearchTool.Within(null, null, now));
    }

    [Fact]
    public async Task A_refusal_of_the_host_is_told_to_the_model_in_plain_words_with_no_internal_code()
    {
        var egress = new SavedPages.Egress(static _ => new EgressOutcome(null, [], new ErrorBody("AG1-EGR-006", "The request was refused: EgressNotAllowed.")));

        ToolRun run = await _bench.RunWebAsync(ToolNames.WebSearch, """{"query":"x"}""", egress, _time);

        Assert.Equal((ToolStatus.Failed, "AG1-EGR-006"), (run.Status, run.ErrorCode));
        Assert.Equal("error: This chat's access level does not let the web tools reach html.duckduckgo.com without the user's yes. The user can approve the request when asked, or choose Standard or Full access for this chat.\n", run.Text);
    }
}
