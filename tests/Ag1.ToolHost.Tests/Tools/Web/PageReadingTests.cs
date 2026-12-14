using System.IO.Compression;
using System.Text;
using Ag1.Domain.Tools;
using Ag1.ToolHost.Tests.Support;
using Ag1.ToolHost.Tools.Web;
using Ag1.Tools;
using Ag1.Tools.Data;
using Microsoft.Extensions.Time.Testing;

namespace Ag1.ToolHost.Tests.Tools.Web;

/// <summary>
/// <c>web_fetch</c> on real pages saved on 2026-12-03 (<see cref="SavedPages"/>): an encyclopedia article with tables, documentation with
/// code, documentation with a table and code; each read to its main text with headings, lists, tables and code kept and the page's
/// furniture left out, with its title, site and date. Cloudflare's human check and a page that needs JavaScript fail in plain words; a
/// PDF is read where that is cheap; every failure says what happened without an internal code.
/// </summary>
public sealed class PageReadingTests : IDisposable
{
    private readonly ToolBench _bench = new();
    private readonly FakeTimeProvider _time = new(new DateTimeOffset(2026, 12, 3, 12, 0, 0, TimeSpan.Zero));

    public void Dispose() => _bench.Dispose();

    [Fact]
    public async Task An_encyclopedia_article_reads_with_its_headings_and_tables_and_without_its_menus_edit_links_and_reference_marks()
    {
        (WebFetchData data, string text) = await FetchAsync("https://en.wikipedia.org/wiki/Qwen", "article-wikipedia.html");

        Assert.Equal(("Qwen - Wikipedia", "2024-11-29"), (data.Title, data.Published));
        Assert.Contains("\n## ", data.Text, StringComparison.Ordinal);
        Assert.Contains("\n| ", data.Text, StringComparison.Ordinal);
        Assert.Contains("Alibaba", data.Text, StringComparison.Ordinal);
        Assert.DoesNotContain("Jump to content", data.Text, StringComparison.Ordinal);
        Assert.DoesNotContain("[edit]", data.Text, StringComparison.Ordinal);
        Assert.DoesNotContain("[1]", data.Text, StringComparison.Ordinal);
        Assert.Contains("Published: 2024-11-29\n", text, StringComparison.Ordinal);
        Assert.True(data.TotalChars > data.Text.Length || data.Text.Length > 2_000);
    }

    [Fact]
    public async Task Documentation_with_code_keeps_its_code_blocks_and_names_its_site()
    {
        (WebFetchData data, string text) = await FetchAsync("https://developer.mozilla.org/en-US/docs/Web/API/Fetch_API/Using_Fetch", "article-mdn.html");

        Assert.Equal(("Using the Fetch API - Web APIs | MDN", "MDN Web Docs"), (data.Title, data.Site));
        Assert.Contains("```", data.Text, StringComparison.Ordinal);
        Assert.Contains("fetch(", data.Text, StringComparison.Ordinal);
        Assert.DoesNotContain("Skip to main content", data.Text, StringComparison.Ordinal);
        Assert.StartsWith("Fetched: https://developer.mozilla.org/en-US/docs/Web/API/Fetch_API/Using_Fetch\nTitle: Using the Fetch API - Web APIs | MDN\nSite: MDN Web Docs\n", text, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Documentation_with_a_table_keeps_the_table_s_rows_and_cells()
    {
        (WebFetchData data, _) = await FetchAsync("https://docs.python.org/3/library/json.html", "article-python-docs.html");

        Assert.Equal("Python documentation", data.Site);
        string[] rows = [.. data.Text.Split('\n').Where(static line => line.StartsWith('|') && line.Contains("dict", StringComparison.Ordinal))];
        Assert.NotEmpty(rows);
        Assert.Contains(rows, static row => row.Contains("object", StringComparison.Ordinal));
        Assert.Contains("json.dumps", data.Text, StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_check_that_a_visitor_is_human_is_never_read_as_the_page()
    {
        var egress = new SavedPages.Egress(static _ => SavedPages.Answer(403, SavedPages.Bytes("cloudflare-challenge.html"), "text/html"));
        var answered = new SavedPages.Egress(static _ => SavedPages.Answer(200, SavedPages.Bytes("cloudflare-challenge.html"), "text/html"));

        ToolRun forbidden = await _bench.RunWebAsync(ToolNames.WebFetch, """{"url":"https://www.w3.org/WAI/table.pdf"}""", egress, _time);
        ToolRun check = await _bench.RunWebAsync(ToolNames.WebFetch, """{"url":"https://www.w3.org/WAI/table.pdf"}""", answered, _time);

        Assert.Equal("error: www.w3.org refused to show this page to an automated reader (HTTP 403). Try another source.\n", forbidden.Text);
        Assert.Equal(ToolStatus.Failed, check.Status);
        Assert.Equal("error: www.w3.org answered with a check that a visitor is human instead of the page, which web_fetch does not pass. Try another source.\n", check.Text);
    }

    [Fact]
    public async Task A_page_that_shows_nothing_without_JavaScript_says_so()
    {
        byte[] app = "<html><head><title>App</title><script src=a.js></script><script src=b.js></script><script>boot()</script></head><body><noscript>You need to enable JavaScript to run this app.</noscript><div id=root></div></body></html>"u8.ToArray();

        ToolRun run = await _bench.RunWebAsync(ToolNames.WebFetch, """{"url":"https://app.example.com/"}""", new SavedPages.Egress(_ => SavedPages.Answer(200, app, "text/html")), _time);

        Assert.Equal("error: app.example.com shows this page only with JavaScript, which web_fetch does not run, so it has no text to read. Try another source or a text version of the page.\n", run.Text);
    }

    [Theory]
    [InlineData(401, "asks for a sign-in")]
    [InlineData(404, "has no page at this address (HTTP 404)")]
    [InlineData(410, "has no page at this address (HTTP 410)")]
    [InlineData(429, "is limiting how often it is asked")]
    [InlineData(503, "had an error of its own (HTTP 503)")]
    public async Task A_site_s_refusal_says_in_plain_words_what_happened(int status, string words)
    {
        ToolRun run = await _bench.RunWebAsync(ToolNames.WebFetch, """{"url":"https://docs.example.org/page"}""", new SavedPages.Egress(_ => SavedPages.Answer(status, [], "text/html")), _time);

        Assert.Equal((ToolStatus.Failed, "AG1-TOL-022"), (run.Status, run.ErrorCode));
        Assert.StartsWith("error: docs.example.org " + words, run.Text, StringComparison.Ordinal);
        Assert.DoesNotContain("AG1-", run.Text, StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_page_larger_than_the_limit_is_read_in_its_first_part_and_says_so()
    {
        byte[] page = Encoding.UTF8.GetBytes("<html><title>Long</title><main><p>" + new string('w', 500) + "</p></main></html>");

        ToolRun run = await _bench.RunWebAsync(ToolNames.WebFetch, """{"url":"https://docs.example.org/long"}""", new SavedPages.Egress(_ => SavedPages.Answer(200, page, "text/html", truncated: true)), _time);

        Assert.Contains("Note: The page is larger than 1 MB; only its first part was read.\n", run.Text, StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_pdf_made_from_text_reads_as_its_text_and_one_whose_text_cannot_be_read_says_so()
    {
        byte[] simple = SimplePdf("Qwen 4 technical report", "The models were released in November.");

        ToolRun read = await _bench.RunWebAsync(ToolNames.WebFetch, """{"url":"https://papers.example.org/qwen4.pdf"}""", new SavedPages.Egress(_ => SavedPages.Answer(200, simple, "application/pdf")), _time);
        ToolRun rfc = await _bench.RunWebAsync(ToolNames.WebFetch, """{"url":"https://www.rfc-editor.org/rfc/rfc9700.pdf"}""", new SavedPages.Egress(static _ => SavedPages.Answer(200, SavedPages.Bytes("rfc9700.pdf"), "application/pdf")), _time);

        Assert.Equal("Qwen 4 technical report\nThe models were released in November.", read.Data<WebFetchData>().Text);
        Assert.Contains("Note: The text of a PDF; its layout, tables and pictures are not kept.\n", read.Text, StringComparison.Ordinal);
        if (rfc.Status == ToolStatus.Failed)
        {
            Assert.Equal("error: The text of this PDF could not be read here (it is scanned, or its fonts hide the text). Look for an HTML version of the document.\n", rfc.Text);
        }
        else
        {
            Assert.Contains("OAuth", rfc.Data<WebFetchData>().Text, StringComparison.Ordinal);
        }
    }

    [Fact]
    public void A_page_s_date_comes_from_its_metadata_its_structured_data_or_its_first_time_element()
    {
        static string? Published(string html) => PageReader.ReadPage(html, new Uri("https://example.com/")).Published;

        Assert.Equal("2026-11-30", Published("""<html><head><meta property="article:published_time" content="2026-11-30T08:00:00+00:00"></head><body><p>x</p></body></html>"""));
        Assert.Equal("2026-10-02", Published("""<html><head><script type="application/ld+json">{"@type":"NewsArticle","datePublished": "2026-10-02T09:00:00Z"}</script></head><body><p>x</p></body></html>"""));
        Assert.Equal("2025-01-05", Published("""<html><body><article><time datetime="2025-01-05">5 January</time><p>x</p></article></body></html>"""));
        Assert.Null(Published("""<html><head><meta name="date" content="soon"></head><body><p>x</p></body></html>"""));
    }

    private async Task<(WebFetchData Data, string Text)> FetchAsync(string url, string page)
    {
        var egress = new SavedPages.Egress(_ => SavedPages.Answer(200, SavedPages.Bytes(page), "text/html; charset=utf-8"));
        ToolRun run = await _bench.RunWebAsync(ToolNames.WebFetch, "{\"url\":\"" + url + "\"}", egress, _time);
        Assert.Equal(ToolStatus.Succeeded, run.Status);
        return (run.Data<WebFetchData>(), run.Text);
    }

    /// <summary>A one-page PDF of two lines in Helvetica, its content stream Flate-compressed, as a text editor's export makes one.</summary>
    private static byte[] SimplePdf(string first, string second)
    {
        byte[] content = Encoding.ASCII.GetBytes($"BT /F1 18 Tf 72 720 Td ({first}) Tj 0 -24 Td ({second.Replace("(", "\\(", StringComparison.Ordinal)}) Tj ET");
        using var packed = new MemoryStream();
        using (var deflate = new ZLibStream(packed, CompressionLevel.Optimal, leaveOpen: true))
        {
            deflate.Write(content);
        }

        byte[] stream = packed.ToArray();
        var pdf = new MemoryStream();
        void Write(string text) => pdf.Write(Encoding.ASCII.GetBytes(text));
        Write("%PDF-1.4\n1 0 obj << /Type /Catalog /Pages 2 0 R >> endobj\n2 0 obj << /Type /Pages /Kids [3 0 R] /Count 1 >> endobj\n");
        Write("3 0 obj << /Type /Page /Parent 2 0 R /Resources << /Font << /F1 5 0 R >> >> /Contents 4 0 R >> endobj\n");
        Write($"4 0 obj << /Length {stream.Length} /Filter /FlateDecode >>\nstream\n");
        pdf.Write(stream);
        Write("\nendstream\nendobj\n5 0 obj << /Type /Font /Subtype /Type1 /BaseFont /Helvetica >> endobj\ntrailer << /Root 1 0 R >>\n%%EOF\n");
        return pdf.ToArray();
    }
}
