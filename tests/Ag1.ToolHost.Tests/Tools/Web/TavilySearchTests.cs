using System.Text;
using Ag1.ToolHost.Tests.Support;
using Ag1.ToolHost.Tools.Web;
using Ag1.Tools;
using Ag1.Tools.Data;
using Microsoft.Extensions.Time.Testing;

namespace Ag1.ToolHost.Tests.Tools.Web;

/// <summary>
/// Tavily as the second keyed search of <c>web_search</c> (2026-12-13), on an answer written by hand in the shape docs.tavily.com gives
/// (no live call: there is no key here): the request the tool host sends (a JSON POST to its API, with no key, which the Host adds),
/// its news topic and time range for something recent, the results read into the tool's shape, and the keyless searches when Tavily
/// refuses or cannot be read.
/// </summary>
public sealed class TavilySearchTests : IDisposable
{
    private const string TavilyJson = """
        {"query":"qwen 4 release","answer":null,"images":[],"results":[
          {"title":"Qwen 4 released","url":"https://qwen.example.org/blog/qwen4","content":"The Qwen team released Qwen 4.","score":0.81,"raw_content":null,"published_date":"Sat, 28 Nov 2026 10:00:00 GMT","id":"a1"},
          {"title":"Another","url":"https://news.example.net/qwen","content":"A second page.","score":0.5,"raw_content":null,"id":"a2"},
          {"title":"","url":"https://empty.example.org/","content":"No title.","score":0.1}],
          "response_time":1.67,"usage":{"credits":1},"request_id":"123e4567-e89b-12d3-a456-426614174111"}
        """;

    private readonly ToolBench _bench = new();
    private readonly FakeTimeProvider _time = new(new DateTimeOffset(2026, 12, 3, 12, 0, 0, TimeSpan.Zero));

    public void Dispose() => _bench.Dispose();

    [Fact]
    public void Tavily_s_answer_reads_as_title_address_snippet_and_date_and_what_is_not_its_json_is_unreadable()
    {
        List<WebResult>? results = TavilyResults.Read(Encoding.UTF8.GetBytes(TavilyJson));

        Assert.Equal(
            [("Qwen 4 released", "https://qwen.example.org/blog/qwen4", "The Qwen team released Qwen 4.", "2026-11-28"), ("Another", "https://news.example.net/qwen", "A second page.", null)],
            results!.Select(static result => (result.Title, result.Address, result.Snippet, result.Published)));
        Assert.Empty(TavilyResults.Read("""{"detail":{"error":"Unauthorized"}}"""u8.ToArray())!);
        Assert.Null(TavilyResults.Read("<html>not json</html>"u8.ToArray()));
    }

    [Fact]
    public async Task Tavily_is_asked_first_with_a_json_post_that_carries_no_key()
    {
        var egress = new SavedPages.Egress(static request => request.Target.StartsWith("https://api.tavily.com/", StringComparison.Ordinal)
            ? SavedPages.Answer(200, Encoding.UTF8.GetBytes(TavilyJson), "application/json")
            : SavedPages.Answer(404, []));

        WebSearchData data = (await _bench.RunWebAsync(ToolNames.WebSearch, """{"provider":"tavily","query":"qwen 4 benchmarks"}""", egress, _time)).Data<WebSearchData>();

        Assert.Equal((WebSearchStatus.Results, 2, "https://api.tavily.com/search"), (data.Status, data.Results.Count, data.Endpoint));
        Assert.Equal(("POST", "https://api.tavily.com/search"), (egress.Requests[0].Method, egress.Requests[0].Target));
        Assert.Equal("""{"query":"qwen 4 benchmarks","search_depth":"basic","max_results":20,"topic":"general"}""", egress.Body(0));
        Assert.Equal(["Content-Type", "Accept"], egress.Requests[0].Headers.Select(static header => header.Name), StringComparer.Ordinal);
        Assert.Contains(egress.Requests[0].Headers, static header => header is { Name: "Content-Type", Value: "application/json" });
        Assert.DoesNotContain("tvly", egress.Requests[0].Target + egress.Body(0), StringComparison.OrdinalIgnoreCase);
        Assert.Single(egress.Requests);
    }

    [Fact]
    public async Task A_question_about_something_recent_asks_Tavily_s_news_topic_within_the_recency()
    {
        var egress = new SavedPages.Egress(static request => request.Target.StartsWith("https://api.tavily.com/", StringComparison.Ordinal)
            ? SavedPages.Answer(200, Encoding.UTF8.GetBytes(TavilyJson), "application/json")
            : SavedPages.Answer(404, []));

        await _bench.RunWebAsync(ToolNames.WebSearch, """{"provider":"tavily","query":"qwen 4 release","recency":"week"}""", egress, _time);
        await _bench.RunWebAsync(ToolNames.WebSearch, """{"provider":"tavily","query":"latest qwen news"}""", egress, _time);

        int week = egress.Requests.ToList().FindIndex(static request => request.Target.Contains("tavily", StringComparison.Ordinal));
        int latest = egress.Requests.ToList().FindLastIndex(static request => request.Target.Contains("tavily", StringComparison.Ordinal));
        Assert.Equal("""{"query":"qwen 4 release","search_depth":"basic","max_results":20,"topic":"news","time_range":"week"}""", egress.Body(week));
        Assert.Equal("""{"query":"latest qwen news","search_depth":"basic","max_results":20,"topic":"news"}""", egress.Body(latest));
    }

    [Theory]
    [InlineData(401, "{\"detail\":{\"error\":\"Unauthorized: missing or invalid API key.\"}}")]
    [InlineData(432, "{\"detail\":{\"error\":\"This request exceeds your plan's set usage limit.\"}}")]
    [InlineData(200, "<html>changed</html>")]
    public async Task When_Tavily_has_no_key_refuses_or_cannot_be_read_the_keyless_searches_answer(int status, string answer)
    {
        var egress = new SavedPages.Egress(request => request.Target.StartsWith("https://api.tavily.com/", StringComparison.Ordinal)
            ? SavedPages.Answer(status, Encoding.UTF8.GetBytes(answer), "application/json")
            : SavedPages.Answer(200, SavedPages.Bytes("duckduckgo-html.html"), "text/html"));

        WebSearchData data = (await _bench.RunWebAsync(ToolNames.WebSearch, """{"provider":"tavily","query":"qwen 4 benchmarks"}""", egress, _time)).Data<WebSearchData>();

        Assert.Equal((WebSearchStatus.Results, "https://html.duckduckgo.com/html/"), (data.Status, data.Endpoint));
        Assert.Equal(["api.tavily.com", "html.duckduckgo.com"], egress.Requests.Select(static request => new Uri(request.Target).Host), StringComparer.Ordinal);
    }

    [Fact]
    public void Tavily_s_order_is_Tavily_then_the_keyless_ones_and_Brave_s_is_unchanged()
    {
        Assert.Equal(["tavily", "duckduckgo", "bing"], WebSearchTool.Order("tavily"), StringComparer.Ordinal);
        Assert.Equal(["brave", "duckduckgo", "bing"], WebSearchTool.Order("brave"), StringComparer.Ordinal);
    }
}
