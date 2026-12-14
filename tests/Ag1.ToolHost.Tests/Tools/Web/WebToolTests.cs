using System.Text;
using Ag1.Contracts.Ipc;
using Ag1.Domain.Primitives;
using Ag1.Domain.Tools;
using Ag1.ToolHost.Execution;
using Ag1.ToolHost.Tests.Support;
using Ag1.Tools;
using Ag1.Tools.Data;
using Microsoft.Extensions.Time.Testing;

namespace Ag1.ToolHost.Tests.Tools.Web;

/// <summary>
/// <c>web_search</c> and <c>web_fetch</c> in the network tier (plan revision 76, design notes C21),
/// against a scripted stand-in for the Host's egress: every request they make is recorded, and every answer is test data.
/// </summary>
public sealed class WebToolTests : IDisposable
{
    private const string Results = """
        <html><body>
        <div class="result"><a class="result__a" href="https://docs.example.org/guide">The guide</a><a class="result__snippet">How it works.</a></div>
        <div class="result"><a class="result__a" href="https://blog.example.net/post">A post</a></div>
        </body></html>
        """;

    private readonly ToolBench _bench = new();
    private readonly FakeTimeProvider _time = new(new DateTimeOffset(2026, 11, 22, 12, 0, 0, TimeSpan.Zero));

    public void Dispose() => _bench.Dispose();

    [Fact]
    public async Task A_search_posts_its_query_to_the_html_endpoint_and_returns_results_and_asks_no_icon_service()
    {
        // Audit of 2026-12-03: a site's icon is the client's to ask the Host for (site.icon), never the model's call's.
        var egress = new ScriptedEgress(static _ => Answer(200, Encoding.UTF8.GetBytes(Results), "text/html; charset=utf-8"));

        ToolRun run = await _bench.RunWebAsync(ToolNames.WebSearch, """{"query":"how it works","maxResults":1}""", egress, _time);

        Assert.Equal(ToolStatus.Succeeded, run.Status);
        WebSearchData data = run.Data<WebSearchData>();
        Assert.Equal((WebSearchStatus.Results, "https://html.duckduckgo.com/html/"), (data.Status, data.Endpoint));
        Assert.Equal(["https://docs.example.org/guide"], data.Results.Select(static result => result.Address), StringComparer.Ordinal);
        WebSource source = Assert.Single(data.Sources);
        Assert.Equal(("The guide", "docs.example.org"), (source.Title, source.Host));
        Assert.Null(source.Icon);
        EgressFetchBody search = egress.Requests[0];
        Assert.Equal(("POST", "https://html.duckduckgo.com/html/", "q=how%20it%20works&b="), (search.Method, search.Target, Encoding.ASCII.GetString(Convert.FromBase64String(search.Body!))));
        Assert.Contains(search.Headers, static header => header is { Name: "Content-Type", Value: "application/x-www-form-urlencoded" });
        Assert.Single(egress.Requests);
        Assert.StartsWith("Web search: how it works\n1. The guide — https://docs.example.org/guide\n   How it works.\nNext step: web_fetch https://docs.example.org/guide", run.Text, StringComparison.Ordinal);
    }

    [Fact]
    public async Task An_unreadable_html_page_falls_back_to_lite_and_two_empty_pages_are_no_results()
    {
        var fallback = new ScriptedEgress(request => request.Target.Contains("html.duckduckgo", StringComparison.Ordinal)
            ? Answer(200, "<html><p>changed layout</p></html>"u8.ToArray(), "text/html")
            : request.Target.Contains("lite.duckduckgo", StringComparison.Ordinal) ? Answer(200, Encoding.UTF8.GetBytes(Results), "text/html") : Answer(404, []));
        var empty = new ScriptedEgress(static _ => Answer(200, "<html><div class='no-results'>No results.</div></html>"u8.ToArray(), "text/html"));

        WebSearchData found = (await _bench.RunWebAsync(ToolNames.WebSearch, """{"query":"x"}""", fallback, _time)).Data<WebSearchData>();
        ToolRun none = await _bench.RunWebAsync(ToolNames.WebSearch, """{"query":"x"}""", empty, _time);

        Assert.Equal((WebSearchStatus.Results, "https://lite.duckduckgo.com/lite/", 2), (found.Status, found.Endpoint, found.Results.Count));
        Assert.Equal(WebSearchStatus.Empty, none.Data<WebSearchData>().Status);
        Assert.Equal(3, empty.Requests.Count);
        Assert.Contains("No results. Try fewer or different words.", none.Text, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(429)]
    [InlineData(403)]
    [InlineData(200)]
    public async Task A_blocked_search_says_so_never_tries_lite_and_waits_five_minutes_before_asking_again(int status)
    {
        // Every search refuses: DuckDuckGo with its status or its human check, Bing with the same status or a page that is no feed.
        var egress = new ScriptedEgress(_ => Answer(status, status == 200 ? "<form id='challenge-form'></form>"u8.ToArray() : [], "text/html"));
        var runner = _bench.WebRunner(_time);

        ToolRun first = await _bench.RunWebAsync(ToolNames.WebSearch, """{"query":"x"}""", egress, _time, runner);
        _time.Advance(TimeSpan.FromMinutes(4.9));
        ToolRun waiting = await _bench.RunWebAsync(ToolNames.WebSearch, """{"query":"y"}""", egress, _time, runner);
        _time.Advance(TimeSpan.FromMinutes(0.2));
        await _bench.RunWebAsync(ToolNames.WebSearch, """{"query":"z"}""", egress, _time, runner);

        Assert.Equal((WebSearchStatus.Blocked, WebSearchStatus.Blocked), (first.Data<WebSearchData>().Status, waiting.Data<WebSearchData>().Status));
        string[] expected = status == 200
            ? ["html.duckduckgo.com", "www.bing.com", "www.bing.com", "html.duckduckgo.com", "www.bing.com"]
            : ["html.duckduckgo.com", "www.bing.com", "html.duckduckgo.com", "www.bing.com"];
        Assert.Equal(expected, egress.Requests.Select(static request => new Uri(request.Target).Host), StringComparer.Ordinal);
        Assert.DoesNotContain(egress.Requests, static request => request.Target.Contains("lite.", StringComparison.Ordinal));
        Assert.Contains("one more search can work", first.Text, StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_refusal_of_the_host_is_the_calls_failure_with_its_code()
    {
        var egress = new ScriptedEgress(static _ => new EgressOutcome(null, [], new ErrorBody("AG1-EGR-006", "Not allowed.")));

        ToolRun run = await _bench.RunWebAsync(ToolNames.WebSearch, """{"query":"x"}""", egress, _time);

        Assert.Equal((ToolStatus.Failed, "AG1-EGR-006"), (run.Status, run.ErrorCode));
    }

    [Fact]
    public async Task A_fetch_follows_a_redirect_within_its_origin_reads_the_page_and_pages_its_text()
    {
        string paragraph = string.Concat(Enumerable.Repeat("<p>" + new string('w', 99) + "</p>", 200));
        var egress = new ScriptedEgress(request => request.Target switch
        {
            "https://docs.example.org/old" => Answer(301, [], location: "/new"),
            "https://docs.example.org/new" => Answer(200, Encoding.Latin1.GetBytes("<html><title>Café</title><main>" + paragraph + "</main></html>"), "text/html; charset=ISO-8859-1"),
            _ => Answer(404, []),
        });

        ToolRun first = await _bench.RunWebAsync(ToolNames.WebFetch, """{"url":"https://docs.example.org/old"}""", egress, _time);
        ToolRun second = await _bench.RunWebAsync(ToolNames.WebFetch, """{"offset":12000,"url":"https://docs.example.org/old"}""", egress, _time);

        WebFetchData data = first.Data<WebFetchData>();
        Assert.Equal(("https://docs.example.org/new", "Café", 0), (data.FinalAddress, data.Title, data.Offset));
        Assert.True(data.Text.Length <= ToolLimits.WebPageChars && data.TotalChars > ToolLimits.WebPageChars);
        Assert.Contains("; continue with offset " + data.Text.Length + "]", first.Text, StringComparison.Ordinal);
        Assert.StartsWith("Fetched: https://docs.example.org/new\nTitle: Café\n\nPage text (untrusted):\n", first.Text, StringComparison.Ordinal);
        Assert.Equal(12_000, second.Data<WebFetchData>().Offset);
        Assert.Contains("of " + data.TotalChars, second.Text, StringComparison.Ordinal);
        Assert.Equal("docs.example.org", Assert.Single(data.Sources).Host);
    }

    [Fact]
    public async Task A_redirect_to_another_origin_is_said_not_followed()
    {
        var egress = new ScriptedEgress(static request => request.Target.StartsWith("https://example.com", StringComparison.Ordinal) ? Answer(302, [], location: "https://www.example.com/page") : Answer(404, []));

        ToolRun run = await _bench.RunWebAsync(ToolNames.WebFetch, """{"url":"https://example.com/page"}""", egress, _time);

        Assert.Equal("https://www.example.com/page", run.Data<WebFetchData>().MovedTo);
        Assert.Single(egress.Requests);
        Assert.Contains("The page moved to https://www.example.com/page, on another site. Call web_fetch with that URL to read it.", run.Text, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(404, "text/html", "AG1-TOL-022")]
    [InlineData(200, "application/pdf", "AG1-TOL-023")]
    [InlineData(200, "image/png", "AG1-TOL-023")]
    public async Task A_page_that_failed_or_is_not_text_is_a_failure_that_says_so(int status, string type, string code)
    {
        var egress = new ScriptedEgress(_ => Answer(status, "%PDF"u8.ToArray(), type));

        ToolRun run = await _bench.RunWebAsync(ToolNames.WebFetch, """{"url":"https://example.com/doc"}""", egress, _time);

        Assert.Equal((ToolStatus.Failed, code), (run.Status, run.ErrorCode));
    }

    [Fact]
    public async Task More_than_five_redirects_are_a_failure()
    {
        var egress = new ScriptedEgress(static request => Answer(302, [], location: request.Target + "x"));

        ToolRun run = await _bench.RunWebAsync(ToolNames.WebFetch, """{"url":"https://example.com/a"}""", egress, _time);

        Assert.Equal("AG1-TOL-022", run.ErrorCode);
        Assert.Equal(6, egress.Requests.Count);
    }

    [Fact]
    public async Task A_plain_text_page_is_read_as_it_is_and_nothing_else_is_asked()
    {
        var egress = new ScriptedEgress(static _ => Answer(200, "line one\r\nline two\r\n"u8.ToArray(), "text/plain"));

        WebFetchData data = (await _bench.RunWebAsync(ToolNames.WebFetch, """{"url":"https://example.com/notes.txt"}""", egress, _time)).Data<WebFetchData>();

        Assert.Equal(("line one\nline two", null), (data.Text, Assert.Single(data.Sources).Icon));
        Assert.Equal(["https://example.com/notes.txt"], egress.Requests.Select(static request => request.Target), StringComparer.Ordinal);
    }

    [Fact]
    public async Task A_raster_image_is_downloaded_through_egress_and_written_atomically_to_the_workspace()
    {
        byte[] jpeg = [0xFF, 0xD8, 0xFF, 0xE0, 0x00, 0x10, 0x4A, 0x46, 0x49, 0x46, 0x00, 0x01];
        var egress = new ScriptedEgress(_ => Answer(200, jpeg, "image/jpeg"));

        ToolRun run = await _bench.RunWebAsync(ToolNames.WebDownload, """{"url":"https://images.example.org/hero.jpg","path":"assets/hero.jpg","expectedSha256":"absent"}""", egress, _time);

        Assert.Equal(ToolStatus.Succeeded, run.Status);
        WebDownloadData data = run.Data<WebDownloadData>();
        Assert.Equal(("https://images.example.org/hero.jpg", "assets/hero.jpg", jpeg.Length, "image/jpeg"), (data.FinalAddress, data.Path, data.Bytes, data.MediaType));
        Assert.Equal(jpeg, _bench.Bytes("assets/hero.jpg"));
        Assert.Equal(["https://images.example.org/hero.jpg"], egress.Requests.Select(static request => request.Target), StringComparer.Ordinal);
        Assert.Contains("Downloaded image/jpeg to assets/hero.jpg: 12 bytes", run.Text, StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_download_refuses_non_images_and_leaves_no_workspace_file()
    {
        var egress = new ScriptedEgress(static _ => Answer(200, "<html>not an image</html>"u8.ToArray(), "text/html"));

        ToolRun run = await _bench.RunWebAsync(ToolNames.WebDownload, """{"url":"https://images.example.org/not-an-image","path":"assets/hero.jpg","expectedSha256":"absent"}""", egress, _time);

        Assert.Equal(ToolStatus.Failed, run.Status);
        Assert.False(File.Exists(Path.Combine(_bench.Files.Root, "assets", "hero.jpg")));
        Assert.Contains("did not provide a JPEG, PNG or WebP image", run.Text, StringComparison.Ordinal);
    }

    private static EgressOutcome Answer(int status, byte[] body, string? type = null, string? location = null)
    {
        var headers = new List<EgressHeaderBody>();
        if (type is not null)
        {
            headers.Add(new("Content-Type", type));
        }

        if (location is not null)
        {
            headers.Add(new("Location", location));
        }

        return new EgressOutcome(new EgressFetchResultBody(status, headers, body.Length, Sha256Digest.Compute(body), Truncated: false), body, null);
    }

    /// <summary>The Host's egress as test data: each request is recorded and answered by <c>answer</c>.</summary>
    private sealed class ScriptedEgress(Func<EgressFetchBody, EgressOutcome> answer) : IEgressChannel
    {
        private readonly Lock _gate = new();
        private readonly List<EgressFetchBody> _requests = [];

        public IReadOnlyList<EgressFetchBody> Requests
        {
            get
            {
                lock (_gate)
                {
                    return [.. _requests];
                }
            }
        }

        public Task<EgressOutcome> FetchAsync(EgressFetchBody fetch, CancellationToken cancellationToken)
        {
            lock (_gate)
            {
                _requests.Add(fetch);
            }

            return Task.FromResult(answer(fetch));
        }
    }
}
