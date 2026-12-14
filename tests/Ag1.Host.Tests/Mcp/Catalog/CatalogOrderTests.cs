using System.Globalization;
using Ag1.Contracts.Ipc;
using Ag1.Host.Mcp.Catalog;
using Ag1.Host.Tests.Mcp.Catalog.Support;

namespace Ag1.Host.Tests.Mcp.Catalog;

/// <summary>
/// The directory's order and its categories (the owner's "an entire searchable catalog where I can just pick and choose"): the curated
/// list first in its rank, the registry's own record standing in for a curated one with its rank kept; then servers whose publisher the
/// registry checked by its domain, then those with a website or repository, then the rest, and last the servers of a publisher that lists
/// more than a hundred; search covers every server; each category narrows the list as its name says.
/// </summary>
public sealed class CatalogOrderTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 3, 12, 0, 0, TimeSpan.Zero);

    [Fact]
    public void The_curated_come_first_in_their_rank_as_the_registrys_record_with_their_rank_kept_and_a_bulk_publisher_comes_last()
    {
        CatalogEntry[] curated =
        [
            One("io.github.octo/first", "First.", icons: ",\"icons\":[{\"src\":\"https://raw.githubusercontent.com/octo/first/main/icon.png\"}]") with { Rank = 1, Stars = 900 },
            One("io.github.octo/second", "Second, as shipped.") with { Rank = 2, Stars = 500 },
        ];
        IReadOnlyList<CatalogEntry> registry =
        [
            One("io.github.lone/tool", "Tool."),
            One("io.github.octo/second", "Second, as the registry has it now.", version: "3.0.0"),
            One("io.github.octo/first", "First, newer."),
            .. Enumerable.Range(0, CatalogCuration.BulkPublisher + 1).Select(static index => One("io.github.spam/tool-" + index.ToString(CultureInfo.InvariantCulture), "Spam.")),
        ];

        IReadOnlyList<CatalogEntry> merged = Merge(registry, curated);

        Assert.Equal(["io.github.octo/first", "io.github.octo/second", "io.github.lone/tool"], merged.Take(3).Select(static entry => entry.Id), StringComparer.Ordinal);
        Assert.Equal(registry.Count, merged.Count);
        Assert.Equal(("Second, as the registry has it now.", "3.0.0", 2, 500), (merged[1].Description, merged[1].Version, merged[1].Rank, merged[1].Stars));
        Assert.Equal(("First, newer.", "raw.githubusercontent.com"), (merged[0].Description, Assert.Single(merged[0].Icons).Source.Host));
        Assert.All(merged.Skip(3), static entry => Assert.True(entry.Bulk));
        Assert.False(merged[2].Bulk);
    }

    [Fact]
    public void With_nothing_typed_the_order_is_curated_then_checked_publishers_then_those_with_a_home_then_the_rest_then_bulk()
    {
        IReadOnlyList<CatalogEntry> entries = Merge(
            [
                One("io.github.plain/bare", "Bare.", updated: "2026-12-02T00:00:00Z"),
                One("io.github.octo/older", "Has a home.", home: true, updated: "2026-10-01T00:00:00Z"),
                One("com.acme/checked", "Its publisher's domain was checked.", home: true, updated: "2026-01-01T00:00:00Z"),
                One("io.github.octo/newer", "Has a home.", home: true, updated: "2026-11-01T00:00:00Z"),
                .. Enumerable.Range(0, CatalogCuration.BulkPublisher + 1).Select(static index => One("io.github.spam/tool-" + index.ToString("D3", CultureInfo.InvariantCulture), "Spam.", home: true, updated: "2026-12-03T00:00:00Z")),
            ],
            [One("io.github.star/two", "Two.") with { Rank = 2 }, One("io.github.star/one", "One.") with { Rank = 1 }]);

        string[] order = [.. CatalogSearch.Rank(entries, []).Select(static entry => entry.Id)];

        Assert.Equal(["io.github.star/one", "io.github.star/two", "com.acme/checked", "io.github.octo/newer", "io.github.octo/older", "io.github.plain/bare"], order.Take(6), StringComparer.Ordinal);
        Assert.All(order.Skip(6), static id => Assert.StartsWith("io.github.spam/", id, StringComparison.Ordinal));
    }

    [Fact]
    public void Search_covers_every_server_bulk_included_and_a_curated_server_ranks_above_an_equal_match()
    {
        IReadOnlyList<CatalogEntry> entries = Merge(
            [
                One("io.github.octo/notes", "Notes."),
                .. Enumerable.Range(0, CatalogCuration.BulkPublisher + 1).Select(static index => One("io.github.spam/tool-" + index.ToString(CultureInfo.InvariantCulture), index == 7 ? "A rare zebra." : "Spam.")),
            ],
            [One("io.github.star/notes", "Notes.") with { Rank = 1 }]);

        string[] notes = [.. CatalogSearch.Rank(entries, CatalogSearch.Words("notes")).Select(static entry => entry.Id)];
        string[] zebra = [.. CatalogSearch.Rank(entries, CatalogSearch.Words("zebra")).Select(static entry => entry.Id)];

        Assert.Equal(["io.github.star/notes", "io.github.octo/notes"], notes, StringComparer.Ordinal);
        Assert.Equal(["io.github.spam/tool-7"], zebra, StringComparer.Ordinal);
    }

    [Fact]
    public void Each_category_narrows_the_list_as_its_name_says_and_recently_added_is_newest_first()
    {
        IReadOnlyList<CatalogEntry> entries = Merge(
            [
                One("io.github.octo/remote", "Remote.", published: "2026-11-20T00:00:00Z"),
                One("io.github.octo/local", "Local.", npm: true, published: "2026-11-25T00:00:00Z"),
                One("io.github.octo/keyed", "Keyed.", headers: "[{\"name\":\"Authorization\",\"isRequired\":true,\"isSecret\":true}]", published: "2026-06-01T00:00:00Z"),
            ],
            [One("io.github.star/one", "One.", published: "2025-01-01T00:00:00Z") with { Rank = 1 }]);
        McpCatalogSourceBody source = new("Test", CatalogRefresher.Registry, Now.ToString("O", CultureInfo.InvariantCulture), false, entries.Count, null);

        string[] Ids(string category) => [.. CatalogSearch.Page(entries, new McpCatalogListBody(Category: category), source, Mark, Now).Entries.Select(static entry => entry.Id)];
        McpCatalogPageBody all = CatalogSearch.Page(entries, new McpCatalogListBody(), source, Mark, Now);

        Assert.Equal(["io.github.star/one"], Ids(McpCatalogCategories.Featured), StringComparer.Ordinal);
        Assert.Equal(["io.github.octo/local"], Ids(McpCatalogCategories.Local), StringComparer.Ordinal);
        Assert.Equal(["io.github.octo/keyed", "io.github.octo/remote", "io.github.star/one"], Ids(McpCatalogCategories.Remote).Order(StringComparer.Ordinal), StringComparer.Ordinal);
        Assert.DoesNotContain("io.github.octo/keyed", Ids(McpCatalogCategories.NoCredentials), StringComparer.Ordinal);
        Assert.Equal(["io.github.octo/local", "io.github.octo/remote"], Ids(McpCatalogCategories.New), StringComparer.Ordinal);
        Assert.Equal(
            [("all", "All servers", 4), ("featured", "Featured", 1), ("local", "Runs on this PC", 1), ("remote", "Remote", 3), ("no-credentials", "Needs no key", 3), ("new", "Recently added", 2)],
            all.Categories.Select(static category => (category.Id, category.Label, category.Count)));
        Assert.Equal((true, 0), (all.Entries[0].Featured, all.Recent.Count));
    }

    /// <summary>The registry's entries merged with the curated list, in the directory's order, as the index shows them.</summary>
    private static IReadOnlyList<CatalogEntry> Merge(IEnumerable<CatalogEntry> registry, IReadOnlyList<CatalogEntry> curated)
    {
        CatalogIndex index = CatalogIndexBuilder.FromEntries(registry, curated);
        return [.. index.Order.Select(row => index.Held(row)!)];
    }

    private static McpCatalogEntryBody Mark(CatalogEntry entry) =>
        new(entry.Id, entry.Name, entry.Description, entry.Publisher, entry.Version, entry.Initials, entry.Local, entry.Remote, entry.CredentialsRequired, Featured: entry.Featured, Stars: entry.Stars);

    private static CatalogEntry One(string id, string description, string version = "1.0.0", bool home = false, string icons = "", string? updated = null, string published = "2026-01-01T00:00:00Z", bool npm = false, string headers = "[]")
    {
        string server = icons + (home ? ",\"websiteUrl\":\"https://" + id.Replace('/', '-') + ".example.dev\"" : string.Empty)
            + (npm ? RegistryPages.Npm("@octo/" + id[(id.IndexOf('/', StringComparison.Ordinal) + 1)..], version) : RegistryPages.Remote("https://mcp.example.dev/" + id.Replace('/', '-'), headers));
        CatalogEntry entry = Assert.Single(RegistryPages.Read(RegistryPages.Page(null, RegistryPages.Item(id, description, version, server, published: updated ?? published))));
        return updated is null ? entry : entry with { PublishedAt = DateTimeOffset.Parse(published, CultureInfo.InvariantCulture) };
    }
}
