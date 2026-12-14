using Ag1.ToolHost.Tools.Web;
using Ag1.Tools.Data;

namespace Ag1.ToolHost.Tests.Tools.Web;

/// <summary>
/// The tool host's HTML reading (plan revision 76, design notes C21): the tokenizer, DuckDuckGo's
/// result pages and a page read into Markdown. Every page here is test data written by hand in the shape of the real ones.
/// </summary>
public sealed class HtmlReadingTests
{
    private const string HtmlResults = """
        <!DOCTYPE html><html><head><title>rust ownership at DuckDuckGo</title></head><body>
        <div class="result results_links results_links_deep web-result">
          <h2 class="result__title"><a rel="nofollow" class="result__a" href="//duckduckgo.com/l/?uddg=https%3A%2F%2Fdoc.rust-lang.org%2Fbook%2Fch04-00-understanding-ownership.html&amp;rut=abc">Understanding <b>Ownership</b> - The Rust Programming Language</a></h2>
          <a class="result__snippet" href="//duckduckgo.com/l/?uddg=x">Ownership is Rust&#x27;s most unique   feature
          and has deep implications.</a>
        </div>
        <div class="result"><h2><a class="result__a" href="https://doc.rust-lang.org/book/ch04-00-understanding-ownership.html?utm_source=ddg#top">The same page again</a></h2></div>
        <div class="result"><h2><a class="result__a" href="https://duckduckgo.com/y.js?ad=1">An advertisement</a></h2></div>
        <div class="result"><h2><a class="result__a" href="https://user:pw@example.com/">Credentials in a link</a></h2></div>
        <div class="result"><h2><a class="result__a" href="javascript:alert(1)">Not a web page</a></h2></div>
        <div class="result"><h2><a class="result__a" href="https://blog.example.org/borrowing">Borrowing explained</a></h2>
          <div class="result__snippet">A post about <script>steal()</script>borrowing.</div></div>
        </body></html>
        """;

    private const string LiteResults = """
        <html><body><table>
        <tr><td>1.&nbsp;</td><td><a rel="nofollow" href="https://www.python.org/doc/" class='result-link'>Python Documentation</a></td></tr>
        <tr><td>&nbsp;</td><td class='result-snippet'>The official home of the Python documentation.</td></tr>
        <tr><td>2.&nbsp;</td><td><a rel="nofollow" href="https://docs.python.org/3/" class='result-link'>Python 3 docs</a></td></tr>
        </table></body></html>
        """;

    [Fact]
    public void The_tokenizer_reads_tags_attributes_and_text_and_keeps_scripts_raw()
    {
        List<HtmlToken> tokens = HtmlTokenizer.Tokenize("""<!-- c --><P Class='a b' data-x=1 hidden>Fish &amp; chips<br/><script>if (a < b) { "</p>" }</script>2 < 3</p>""");

        Assert.Equal(
            [(HtmlTokenKind.Start, "p", ""), (HtmlTokenKind.Text, "", "Fish & chips"), (HtmlTokenKind.Start, "br", ""), (HtmlTokenKind.Start, "script", ""), (HtmlTokenKind.Text, "", "if (a < b) { \"</p>\" }"), (HtmlTokenKind.End, "script", ""), (HtmlTokenKind.Text, "", "2 "), (HtmlTokenKind.Text, "", "<"), (HtmlTokenKind.Text, "", " 3"), (HtmlTokenKind.End, "p", "")],
            tokens.Select(static token => (token.Kind, token.Name, token.Text)));
        Assert.True(tokens[0].HasClass("b"));
        Assert.Equal(("1", ""), (tokens[0].Attribute("data-x"), tokens[0].Attribute("hidden")));
        Assert.True(tokens[2].SelfClosing);
    }

    [Theory]
    [InlineData("<a href=\"x")]
    [InlineData("<script>never closed")]
    [InlineData("<<<>>>&&&;;")]
    [InlineData("<!-- never closed")]
    [InlineData("</>")]
    public void Malformed_markup_never_fails(string html)
    {
        _ = HtmlTokenizer.Tokenize(html);
        _ = DuckDuckGoPage.Read(html);
        _ = PageReader.Read(html, new Uri("https://example.com/"));
    }

    [Fact]
    public void Tokens_are_bounded()
    {
        string huge = string.Concat(Enumerable.Repeat("<b>", (HtmlTokenizer.MaxTokens / 1) + 10));

        Assert.True(HtmlTokenizer.Tokenize(huge).Count <= HtmlTokenizer.MaxTokens);
    }

    [Fact]
    public void A_results_page_gives_its_results_in_order_unwrapped_and_deduplicated_and_leaves_out_what_is_no_web_page()
    {
        (SearchPageKind kind, List<WebResult> results) = DuckDuckGoPage.Read(HtmlResults);

        Assert.Equal(SearchPageKind.Results, kind);
        Assert.Equal(
            [
                ("Understanding Ownership - The Rust Programming Language", "https://doc.rust-lang.org/book/ch04-00-understanding-ownership.html", "Ownership is Rust's most unique feature and has deep implications."),
                ("Borrowing explained", "https://blog.example.org/borrowing", "A post about borrowing."),
            ],
            results.Select(static result => (result.Title, result.Address, result.Snippet)));
    }

    [Fact]
    public void A_lite_page_gives_its_results_with_the_snippet_that_follows_each()
    {
        (SearchPageKind kind, List<WebResult> results) = DuckDuckGoPage.Read(LiteResults);

        Assert.Equal(SearchPageKind.Results, kind);
        Assert.Equal([("Python Documentation", "The official home of the Python documentation."), ("Python 3 docs", "")], results.Select(static result => (result.Title, result.Snippet)));
    }

    [Theory]
    [InlineData("""<html><body><form id="challenge-form" action="/d.js"><p>Please complete the following challenge</p></form></body></html>""", "Blocked")]
    [InlineData("""<html><body><div class="anomaly-modal__title">Unfortunately, bots use DuckDuckGo too.</div><a class="result__a" href="https://example.com/">x</a></body></html>""", "Blocked")]
    [InlineData("""<html><body><form action="//duckduckgo.com/anomaly.js?sv=html"></form></body></html>""", "Blocked")]
    [InlineData("""<html><body><div class="no-results">No results.</div></body></html>""", "Empty")]
    [InlineData("""<html><body><p>No results.</p></body></html>""", "Empty")]
    [InlineData("""<html><body><p>Something else entirely.</p></body></html>""", "Unreadable")]
    [InlineData("""<html><body><a class="result__a" href="https://duckduckgo.com/about">only our own</a></body></html>""", "Unreadable")]
    public void A_page_is_blocked_empty_or_unreadable_when_it_says_so(string html, string expected) =>
        Assert.Equal(Enum.Parse<SearchPageKind>(expected), DuckDuckGoPage.Read(html).Kind);

    [Theory]
    [InlineData("https://a.example/x/?utm_source=q&id=4#frag", "https://a.example/x?id=4")]
    [InlineData("https://A.Example/", "https://a.example")]
    [InlineData("https://a.example/p?gclid=1&fbclid=2", "https://a.example/p")]
    [InlineData("https://a.example:8443/p", "https://a.example:8443/p")]
    public void Duplicates_are_compared_without_fragments_tracking_and_a_trailing_slash(string address, string canonical) =>
        Assert.Equal(canonical, DuckDuckGoPage.Canonical(address));

    [Fact]
    public void A_page_reads_as_markdown_from_its_main_content_without_what_is_never_content()
    {
        const string Page = """
            <html><head><title>Plain title</title><meta property="og:title" content="Retry examples"><style>p{}</style></head>
            <body><header><nav><a href="/">Home</a></nav></header>
            <aside>Related links</aside>
            <main><h1>Retries</h1><p>Retry with   <a href="/docs/backoff">back-off</a>, never <code>sleep</code>.<p>Second paragraph.
            <ul><li>one<li>two</ul>
            <pre>for i in range(3):
                call()</pre>
            <table><tr><th>Name</th><th>Value</th></tr><tr><td>tries</td><td>3</td></tr></table>
            <div hidden>secret</div><div aria-hidden="true">decor</div><img alt="a chart"><script>track()</script>
            </main><footer>(c) site</footer></body></html>
            """;

        (string title, string text) = PageReader.Read(Page, new Uri("https://example.org/docs/retry"));

        Assert.Equal("Retry examples", title);
        Assert.Equal(
            "# Retries\n\nRetry with [back-off](https://example.org/docs/backoff), never `sleep`.\n\nSecond paragraph.\n\n- one\n- two\n\n```\nfor i in range(3):\n    call()\n```\n\n| Name | Value |\n| --- | --- |\n| tries | 3 |\n\n[image: a chart]",
            text);
    }

    [Fact]
    public void Without_main_the_largest_article_is_read_and_without_either_the_body()
    {
        (_, string article) = PageReader.Read("<body><article>short</article><article><p>The longer article wins.</p></article><p>outside</p></body>", new Uri("https://e.example/"));
        (string title, string body) = PageReader.Read("<html><head><title> A  page </title></head><body><p>Just a body.</p></body></html>", new Uri("https://e.example/"));

        Assert.Equal("The longer article wins.", article);
        Assert.Equal(("A  page", "Just a body."), (title, body));
    }

    [Fact]
    public void Navigation_inside_the_content_is_left_out()
    {
        (_, string text) = PageReader.Read("<body><nav><a href='/'>Home</a> <a href='/blog'>Blog</a></nav><p>The words.</p><div role='navigation'>Menu</div></body>", new Uri("https://e.example/"));

        Assert.Equal("The words.", text);
    }

    [Fact]
    public void A_page_whose_head_is_never_closed_keeps_its_heading()
    {
        // The shape of example.com's page as it is served now: no </head>, no </p>, the style inside the head.
        const string Page = """
            <!doctype html><html lang="en"><head><title>Example Domain</title><meta name="viewport" content="width=device-width, initial-scale=1"><style>body{background:#eee}h1{font-size:1.5em}</style><body><div><h1>Example Domain</h1><p>This domain is for use in documentation examples without needing permission. Avoid use in operations.<p><a href="https://iana.org/domains/example">Learn more</a></div></body></html>
            """;

        (string title, string text) = PageReader.Read(Page, new Uri("https://example.com/"));

        Assert.Equal("Example Domain", title);
        Assert.Equal(
            "# Example Domain\n\nThis domain is for use in documentation examples without needing permission. Avoid use in operations.\n\n[Learn more](https://iana.org/domains/example)",
            text);
    }

    [Fact]
    public void A_documentation_page_keeps_its_headings_steps_code_and_table_and_loses_its_chrome()
    {
        // A page in the shape of a typical documentation site, written for this test: a banner, a cookie dialog, a search box,
        // a sidebar, an ordered list of steps that starts at 3, a nested list, code with its language and a footer.
        const string Page = """
            <!DOCTYPE html><html><head><title>Install | Docs</title><script src="/app.js"></script><link rel="stylesheet" href="/s.css"></head>
            <body><div role="banner"><a href="/">Docs home</a></div>
            <div role="dialog" class="cookie-banner">We use cookies. <button>Accept</button></div>
            <div role="search"><input placeholder="Search"></div>
            <div class="layout"><div role="navigation"><ul><li><a href="/a">A</a><li><a href="/b">B</a></ul></div>
            <article><h1>Install the tool</h1>
            <p>Read the <a href="../requirements">requirements</a> first.</p>
            <h2>Steps</h2>
            <ol start="3"><li>Download it.<li>Run the installer:<ul><li>on Windows, the MSI<li>elsewhere, the archive</ul><li>Check it.</ol>
            <pre><code class="language-PowerShell">winget install tool
            tool --version</code></pre>
            <h3>Versions</h3>
            <table><thead><tr><th>Version</th><th>Date</th></tr></thead><tbody><tr><td>2.0</td><td>2026-11-30</td></tr></tbody></table>
            </article></div>
            <div role="contentinfo">Copyright</div><footer>Terms</footer></body></html>
            """;

        (string title, string text) = PageReader.Read(Page, new Uri("https://docs.example.org/guide/install"));

        Assert.Equal("Install | Docs", title);
        Assert.Equal(
            "# Install the tool\n\nRead the [requirements](https://docs.example.org/requirements) first.\n\n## Steps\n\n"
            + "3. Download it.\n4. Run the installer:\n  - on Windows, the MSI\n  - elsewhere, the archive\n5. Check it.\n\n"
            + "```powershell\nwinget install tool\ntool --version\n```\n\n### Versions\n\n| Version | Date |\n| --- | --- |\n| 2.0 | 2026-11-30 |",
            text);
    }

    [Fact]
    public void Links_that_are_not_to_web_pages_keep_only_their_text()
    {
        (_, string text) = PageReader.Read("""<p><a href="javascript:x()">run</a> and <a href="mailto:a@b.c">mail</a> and <a href="">empty</a></p>""", new Uri("https://e.example/"));

        Assert.Equal("run and mail and empty", text);
    }
}
