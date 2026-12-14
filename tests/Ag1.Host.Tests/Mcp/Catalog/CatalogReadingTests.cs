using Ag1.Contracts.Ipc;
using Ag1.Host.Mcp.Catalog;
using Ag1.Host.Tests.Mcp.Catalog.Support;
using Ag1.Mcp;

namespace Ag1.Host.Tests.Mcp.Catalog;

/// <summary>
/// The MCP catalog read and searched (the owner's request of 2026-12-03): the snapshot this build ships is never empty; everything the
/// registry says is untrusted text, kept plain and bounded, and a record that is not what the registry allows is left out; the filter
/// finds every word and ranks a name above a description; categories and pages are what a Discover page shows.
/// </summary>
public sealed class CatalogReadingTests
{
    [Fact]
    public async Task The_shipped_snapshot_is_read_before_any_refresh_so_discover_is_never_empty_offline()
    {
        using var folder = new TestFolder();
        var store = new CatalogStore(folder.Path);
        CancellationToken ct = TestContext.Current.CancellationToken;

        CatalogEntry context7 = (await store.FindAsync("io.github.upstash/context7", ct))!;
        IReadOnlyList<CatalogEntry> entries = await StoreEntries.AllAsync(store, ct);

        Assert.True(store.Source.Bundled);
        Assert.True(entries.Count > 1_000, "The whole curated list ships, not a handful.");
        Assert.Equal(["microsoft/markitdown", "io.github.netdata/mcp-server", "io.github.upstash/context7"], entries.Take(3).Select(static entry => entry.Id), StringComparer.Ordinal);
        Assert.All(entries, static entry => Assert.True(entry.Featured));
        Assert.Equal(("Context7", "upstash", "CO", "4.9.3"), (context7.Name, context7.Publisher, context7.Initials, context7.Version));
        Assert.Equal(("apify.com", "microsoft"), ((await store.FindAsync("com.apify/apify-mcp-server", ct))!.Publisher, (await store.FindAsync("microsoft/markitdown", ct))!.Publisher));
        Assert.True(context7 is { Local: true, Remote: true, CredentialsRequired: false });
        Assert.True((await store.FindAsync("io.github.netdata/mcp-server", ct))!.CredentialsRequired);
        Assert.False((await store.FindAsync("com.everyapp/openseo", ct))!.CredentialsRequired);
    }

    [Fact]
    public void A_publishers_words_are_kept_as_plain_bounded_text_without_markup_or_hidden_characters()
    {
        string hostile = "<script>alert(1)</script>Reads **files**. See [the docs](https://evil.example/x)‮gnp.exe​ and\r\nmore " + new string('a', 3_000);

        CatalogEntry entry = Assert.Single(RegistryPages.Read(RegistryPages.Page(null, RegistryPages.Item("io.github.octo/tool", hostile, server: RegistryPages.Remote("https://mcp.octo.dev/mcp")))));

        Assert.StartsWith("alert(1) Reads files. See the docsgnp.exe and more aaa", entry.Description, StringComparison.Ordinal);
        Assert.Equal(CatalogText.About, entry.Description.Length);
        Assert.EndsWith("…", entry.Description, StringComparison.Ordinal);
        Assert.DoesNotContain(entry.Description, static c => char.IsControl(c) || c is '‮' or '​' or '<' or '>');
    }

    [Theory]
    [InlineData("no-slash", "Fine.", "1.0.0", "https")]
    [InlineData("io.github.octo/tool", "", "1.0.0", "https")]
    [InlineData("io.github.octo/tool", "Fine.", "two words", "https")]
    [InlineData("io.github.octo/tool", "Fine.", "1.0.0", "http")]
    public void A_record_the_registry_would_not_allow_is_left_out_and_counted(string name, string description, string version, string scheme)
    {
        string page = RegistryPages.Page(null, RegistryPages.Item(name, description, version, RegistryPages.Remote(scheme + "://mcp.example.dev/mcp")), RegistryPages.Item("io.github.octo/kept", "Kept.", server: RegistryPages.Remote("https://ok.example.dev/mcp")));
        using var document = System.Text.Json.JsonDocument.Parse(page);

        (IReadOnlyList<CatalogEntry> entries, int excluded) = RegistryReader.Read(document.RootElement.GetProperty("servers"));

        Assert.Equal("io.github.octo/kept", Assert.Single(entries).Id);
        Assert.Equal(1, excluded);
    }

    [Fact]
    public void A_deleted_server_is_gone_a_deprecated_one_says_so_and_of_one_name_the_latest_is_kept()
    {
        IReadOnlyList<CatalogEntry> entries = RegistryPages.Read(RegistryPages.Page(
            null,
            RegistryPages.Item("io.github.octo/gone", "Gone.", server: RegistryPages.Remote("https://a.example.dev/mcp"), status: "deleted"),
            RegistryPages.Item("io.github.octo/old", "Old.", server: RegistryPages.Remote("https://b.example.dev/mcp"), status: "deprecated"),
            RegistryPages.Item("io.github.octo/two", "First.", "1.0.0", RegistryPages.Remote("https://c.example.dev/mcp"), latest: false),
            RegistryPages.Item("io.github.octo/two", "Second.", "2.0.0", RegistryPages.Remote("https://c.example.dev/mcp"), latest: true)));

        Assert.Equal(["io.github.octo/old", "io.github.octo/two"], entries.Select(static entry => entry.Id).Order(StringComparer.Ordinal), StringComparer.Ordinal);
        Assert.True(entries.Single(static entry => string.Equals(entry.Id, "io.github.octo/old", StringComparison.Ordinal)).Deprecated);
        Assert.Equal("2.0.0", entries.Single(static entry => string.Equals(entry.Id, "io.github.octo/two", StringComparison.Ordinal)).Version);
    }

    [Fact]
    public void Every_word_must_be_found_and_a_name_ranks_above_a_publisher_and_a_description()
    {
        IReadOnlyList<CatalogEntry> entries = RegistryPages.Read(RegistryPages.Page(
            null,
            RegistryPages.Item("io.github.octo/browser", "Drives a web page.", server: RegistryPages.Remote("https://a.example.dev/mcp"), published: "2026-01-01T00:00:00Z"),
            RegistryPages.Item("io.github.browser/notes", "Keeps notes.", server: RegistryPages.Remote("https://b.example.dev/mcp"), published: "2026-11-01T00:00:00Z"),
            RegistryPages.Item("io.github.octo/fetch", "Fetches pages for a browser.", server: RegistryPages.Remote("https://c.example.dev/mcp"), published: "2026-12-01T00:00:00Z"),
            RegistryPages.Item("io.github.octo/files", "Reads local files.", server: RegistryPages.Remote("https://d.example.dev/mcp"))));

        string[] browser = [.. CatalogSearch.Rank(entries, CatalogSearch.Words("Browser")).Select(static entry => entry.Id)];
        string[] both = [.. CatalogSearch.Rank(entries, CatalogSearch.Words("browser pages")).Select(static entry => entry.Id)];
        string[] none = [.. CatalogSearch.Rank(entries, CatalogSearch.Words("browser zebra")).Select(static entry => entry.Id)];

        Assert.Equal(["io.github.octo/browser", "io.github.browser/notes", "io.github.octo/fetch"], browser, StringComparer.Ordinal);
        Assert.Equal(["io.github.octo/fetch"], both, StringComparer.Ordinal);
        Assert.Empty(none);
    }

    [Fact]
    public async Task A_page_has_its_categories_and_a_cursor_to_the_next()
    {
        using var folder = new TestFolder();
        var store = new CatalogStore(folder.Path);
        IReadOnlyList<CatalogEntry> all = await StoreEntries.AllAsync(store, TestContext.Current.CancellationToken);
        DateTimeOffset now = DateTimeOffset.Parse("2026-12-03T20:00:00Z", System.Globalization.CultureInfo.InvariantCulture);
        Func<CatalogEntry, McpCatalogEntryBody> mark = static entry => new McpCatalogEntryBody(entry.Id, entry.Name, entry.Description, entry.Publisher, entry.Version, entry.Initials, entry.Local, entry.Remote, entry.CredentialsRequired);

        McpCatalogPageBody first = CatalogSearch.Page(all, new McpCatalogListBody(Limit: 4), store.Source, mark, now);
        McpCatalogPageBody second = CatalogSearch.Page(all, new McpCatalogListBody(Cursor: first.NextCursor, Limit: 4), store.Source, mark, now);
        McpCatalogPageBody local = CatalogSearch.Page(all, new McpCatalogListBody(Category: McpCatalogCategories.Local), store.Source, mark, now);
        McpException refused = Assert.Throws<McpException>(() => CatalogSearch.Page(all, new McpCatalogListBody(Category: "games"), store.Source, mark, now));

        Assert.Equal((4, all.Count, "4"), (first.Entries.Count, first.Total, first.NextCursor));
        Assert.Empty(first.Recent);
        Assert.Equal(McpCatalogCategories.Every, first.Categories.Select(static category => category.Id), StringComparer.Ordinal);
        Assert.Equal(4, second.Entries.Count);
        Assert.Empty(first.Entries.Select(static entry => entry.Id).Intersect(second.Entries.Select(static entry => entry.Id), StringComparer.Ordinal));
        Assert.All(local.Entries, static entry => Assert.True(entry.Local));
        Assert.Equal(local.Total, first.Categories.Single(static category => string.Equals(category.Id, McpCatalogCategories.Local, StringComparison.Ordinal)).Count);
        Assert.Contains("category", refused.Message, StringComparison.Ordinal);
    }
}
