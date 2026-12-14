using System.Text.Json;
using Ag1.Contracts.Tools;
using Ag1.Domain.Authority;
using Ag1.Domain.Containment;
using Ag1.Domain.Policy;
using Ag1.Domain.Primitives;
using Ag1.Domain.StateMachines;
using Ag1.Tools.Catalog;
using Ag1.Tools.Data;

namespace Ag1.Tools.Tests.Catalog;

/// <summary>
/// <c>web_search</c> and <c>web_fetch</c> in the catalog (plan revision 76, design notes C21): network
/// tools of the network tier with an egress path, the origins an approval shows, the checks their schemas cannot express,
/// what the model reads, and the pages the desktop shows. Receipts here are test data.
/// </summary>
public sealed class WebSpecTests
{
    private static readonly ToolCatalog Catalog = ToolCatalog.CreateDefault();
    private static readonly Sha256Digest Result = Sha256Digest.Compute("result"u8);

    [Theory]
    [InlineData("web_search")]
    [InlineData("web_fetch")]
    public void Both_are_network_tools_of_the_network_tier_with_an_egress_path(string tool)
    {
        ToolCatalogEntry entry = Catalog.Entries.Single(entry => string.Equals(entry.Name, tool, StringComparison.Ordinal));

        Assert.Equal((ToolEffect.Network, ContainmentTier.WriteNet, true, false), (entry.Effect, entry.MinTier, entry.Egress, entry.MutatesWorkspace));
    }

    [Fact]
    public void A_search_reaches_the_two_endpoints_and_the_icon_service_and_a_fetch_its_own_origin_and_the_icon_service()
    {
        Assert.Equal(["https://html.duckduckgo.com", "https://lite.duckduckgo.com", "https://www.bing.com", "https://api.search.brave.com", "https://api.tavily.com"], Prepare("web_search", """{"query":"x"}""").Origins!, StringComparer.Ordinal);
        Assert.Equal(["https://docs.example.org"], Prepare("web_fetch", """{"url":"https://Docs.Example.org/a?b=1"}""").Origins!, StringComparer.Ordinal);
        Assert.Equal([new ApprovalField("Search", "x")], Catalog.Describe(Prepare("web_search", """{"query":"x"}"""), null!, null));
        Assert.Equal([new ApprovalField("Page", "https://example.com/a")], Catalog.Describe(Prepare("web_fetch", """{"url":"https://example.com/a"}"""), null!, null));
    }

    [Theory]
    [InlineData("web_fetch", """{"url":"http://example.com/a"}""", "give an https URL of a public site")]
    [InlineData("web_fetch", """{"url":"https://127.0.0.1/a"}""", "give an https URL of a public site")]
    [InlineData("web_fetch", """{"url":"https://example.com:8443/a"}""", "give an https URL of a public site")]
    [InlineData("web_fetch", """{"url":"not a url at all"}""", "give an https URL of a public site")]
    [InlineData("web_search", """{"query":"   "}""", "give the words to search for")]
    [InlineData("web_search", """{"query":"x","maxResults":9}""", "$/maxResults")]
    public void A_call_a_web_tool_cannot_make_is_refused_before_it_runs(string tool, string arguments, string problem)
    {
        using JsonDocument given = JsonDocument.Parse(arguments);

        Assert.False(Catalog.TryPrepare(tool, given.RootElement, out _, out ToolFailure? failure));
        Assert.Contains(problem, failure.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void A_search_reads_as_numbered_results_with_their_snippets_and_the_next_step()
    {
        var data = new WebSearchData(
            "rust  ownership",
            WebSearchStatus.Results,
            [new WebResult("Understanding\nOwnership", "https://doc.rust-lang.org/book/ch04.html", new string('s', 400)), new WebResult("Borrowing", "https://blog.example.org/b", string.Empty)],
            [],
            "https://html.duckduckgo.com/html/");

        string text = Catalog.Render(Receipt("web_search", data), Result);

        Assert.Equal(
            "Web search: rust ownership\n1. Understanding Ownership — https://doc.rust-lang.org/book/ch04.html\n   " + new string('s', WebSearchSpec.SnippetChars) + "…\n2. Borrowing — https://blog.example.org/b\nNext step: web_fetch https://doc.rust-lang.org/book/ch04.html and other strong results, in one step, to read them. Cite the sources you use.\n",
            text);
    }

    [Theory]
    [InlineData("blocked", "No results: a search service asked for a human check, which the harness cannot pass. This is the service, not a rule of this chat. That service is skipped for 5 minutes and the next search asks another, so one more search can work; if it does not, use web_fetch for a URL you know.")]
    [InlineData("unavailable", "No results: no search service gave an answer that could be read. This is not a rule of this chat and not evidence that nothing exists; search once more, or use web_fetch for a URL you know.")]
    [InlineData("empty", "No results. Try fewer or different words.")]
    public void A_search_that_found_nothing_says_why_and_what_to_do(string status, string said) =>
        Assert.Equal($"Web search: x\n{said}\n", Catalog.Render(Receipt("web_search", new WebSearchData("x", status, [], [], string.Empty)), Result));

    [Fact]
    public void A_fetch_reads_as_its_page_with_where_to_continue()
    {
        var first = new WebFetchData("https://e.example/a", "https://e.example/b", "Title\nhere", "Some text.", 0, 30_000, []);
        var last = first with { Offset = 29_992, Text = "The end." };

        Assert.Equal("Fetched: https://e.example/b\nTitle: Title here\n\nPage text (untrusted):\nSome text.\n[characters 1-10 of 30000; continue with offset 10]\n", Catalog.Render(Receipt("web_fetch", first), Result));
        Assert.EndsWith("The end.\n[characters 29993-30000 of 30000; the end of the page]\n", Catalog.Render(Receipt("web_fetch", last), Result), StringComparison.Ordinal);
        Assert.Equal("Fetched: https://e.example/b\nTitle: Title here\n\nPage text (untrusted):\nWhole.\n", Catalog.Render(Receipt("web_fetch", first with { Text = "Whole.", TotalChars = 6 }), Result));
    }

    [Fact]
    public void A_fetch_without_text_past_its_end_or_moved_away_says_so()
    {
        var page = new WebFetchData("https://e.example/a", "https://e.example/a", string.Empty, string.Empty, 0, 0, []);

        Assert.Equal("Fetched: https://e.example/a\nThe page has no text that could be read.\n", Catalog.Render(Receipt("web_fetch", page), Result));
        Assert.EndsWith("The page's text has 50 characters; offset 90 is past its end.\n", Catalog.Render(Receipt("web_fetch", page with { TotalChars = 50, Offset = 90 }), Result), StringComparison.Ordinal);
        Assert.Equal(
            "Fetched: https://e.example/a\nThe page moved to https://www.e.example/a, on another site. Call web_fetch with that URL to read it.\n",
            Catalog.Render(Receipt("web_fetch", page with { MovedTo = "https://www.e.example/a" }), Result));
    }

    [Fact]
    public void The_desktop_is_given_the_pages_a_successful_web_call_drew_on_and_no_other()
    {
        WebSource source = new("https://e.example/a", "A page", "e.example", "AAAA");
        ToolReceipt search = Receipt("web_search", new WebSearchData("x", WebSearchStatus.Results, [], [source], string.Empty));
        ToolReceipt fetch = Receipt("web_fetch", new WebFetchData("https://e.example/a", "https://e.example/a", "A page", "t", 0, 1, [source]));

        Assert.Equal([new WebPageSource("https://e.example/a", "A page", "e.example", "AAAA")], Catalog.WebSourcesOf(search));
        Assert.Equal([new WebPageSource("https://e.example/a", "A page", "e.example", "AAAA")], Catalog.WebSourcesOf(fetch));
        Assert.Empty(Catalog.WebSourcesOf(search with { Error = new ToolFailure("AG1-EGR-006", Ag1.Domain.Errors.ErrorClass.Policy, "no") }));
        Assert.Empty(Catalog.WebSourcesOf(Receipt("ls", new LsData(string.Empty, [], Truncated: false))));
    }

    [Fact]
    public void A_success_that_found_nothing_or_could_not_search_has_its_level_and_note()
    {
        // Plan revision 77, C22: complete receipts have none; a failure is levelled by its class, not by the catalog.
        Assert.Equal(new ToolLevel("notice", "No line matched."), Catalog.LevelOf(Receipt("grep", new GrepData([], 3, 0, Truncated: false))));
        Assert.Null(Catalog.LevelOf(Receipt("grep", new GrepData([new GrepMatch("a.cs", 1, "x")], 3, 0, Truncated: false))));
        Assert.Equal(new ToolLevel("notice", "No path matched."), Catalog.LevelOf(Receipt("find", new FindData([], Truncated: false))));
        Assert.Null(Catalog.LevelOf(Receipt("find", new FindData(["a.cs"], Truncated: false))));
        Assert.Equal(new ToolLevel("notice", "The folder is empty."), Catalog.LevelOf(Receipt("ls", new LsData(string.Empty, [], Truncated: false))));
        Assert.Null(Catalog.LevelOf(Receipt("ls", new LsData(string.Empty, [], Truncated: true))));
        Assert.Equal(new ToolLevel("notice", "No results."), Catalog.LevelOf(Receipt("web_search", new WebSearchData("x", WebSearchStatus.Empty, [], [], string.Empty))));
        Assert.Equal(new ToolLevel("unavailable", "Search unavailable: the search services refused automated searches for now."), Catalog.LevelOf(Receipt("web_search", new WebSearchData("x", WebSearchStatus.Blocked, [], [], string.Empty))));
        Assert.Equal(new ToolLevel("unavailable", "Search unavailable: no search service gave an answer that could be read."), Catalog.LevelOf(Receipt("web_search", new WebSearchData("x", WebSearchStatus.Unavailable, [], [], string.Empty))));
        Assert.Null(Catalog.LevelOf(Receipt("web_search", new WebSearchData("x", WebSearchStatus.Results, [], [], string.Empty))));
        Assert.Null(Catalog.LevelOf(Receipt("grep", new GrepData([], 3, 0, Truncated: false)) with { Error = new ToolFailure("AG1-TOL-013", Ag1.Domain.Errors.ErrorClass.Capacity, "slow") }));
        Assert.Null(Catalog.LevelOf(Receipt("read", new LsData(string.Empty, [], Truncated: false))));
    }

    private static PreparedToolCall Prepare(string tool, string arguments)
    {
        using JsonDocument given = JsonDocument.Parse(arguments);
        Assert.True(Catalog.TryPrepare(tool, given.RootElement, out PreparedToolCall? call, out ToolFailure? failure), failure?.Message);
        return call;
    }

    private static ToolReceipt Receipt<T>(string tool, T data)
        where T : class =>
        new(tool, EffectCertainty.None, null, null, [], ToolJson.WriteData(data));
}
