using Ag1.Domain.Errors;
using Ag1.Host.Mcp.Catalog;
using Ag1.Host.Tests.Mcp.Catalog.Support;
using Microsoft.Extensions.Time.Testing;

namespace Ag1.Host.Tests.Mcp.Catalog;

/// <summary>
/// Reading the official MCP registry again (2026-12-03): through the egress to the registry's origin alone, page by page along its
/// cursor; kept in the cache file only once every page was read, and read back at the next start, after the curated list; once kept, only
/// the changes since are asked for, with the <c>ETag</c> so that an unchanged registry is not read again, and merged into the kept copy;
/// and a failed reading keeps the catalog as it was and says why.
/// </summary>
public sealed class CatalogRefreshTests : IDisposable
{
    private static readonly DateTimeOffset Noon = new(2026, 12, 3, 12, 0, 0, TimeSpan.Zero);

    private readonly TestFolder _folder = new();
    private readonly ScriptedWeb _registry = new();
    private readonly FakeTimeProvider _time = new(Noon);

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public void Dispose() => _folder.Dispose();

    private static Task<IReadOnlyList<CatalogEntry>> All(CatalogStore store) => StoreEntries.AllAsync(store, Ct);

    [Fact]
    public async Task Every_page_is_read_along_the_cursor_from_the_registry_alone_and_kept_for_the_next_start()
    {
        _registry.Serve(RegistryPages.Url(), 200, RegistryPages.Page("p2", RegistryPages.Item("io.github.octo/one", "One.", server: RegistryPages.Remote("https://one.example.dev/mcp"))), ("ETag", "\"v1\""));
        _registry.Serve(RegistryPages.Url("p2"), 200, RegistryPages.Page(null, RegistryPages.Item("io.github.octo/two", "Two.", server: RegistryPages.Remote("https://two.example.dev/mcp"))));
        var store = new CatalogStore(_folder.Path, _time);
        int shipped = (await All(store)).Count;
        var told = new List<int>();

        int count = await new CatalogRefresher(_registry, store, _time) { Progress = told.Add }.RefreshAsync(Ct);
        var reopened = new CatalogStore(_folder.Path, _time);

        Assert.Equal(shipped + 2, count);
        Assert.Equal(count, (await All(reopened)).Count);
        Assert.Equal(["io.github.octo/one", "io.github.octo/two"], (await All(reopened)).Where(static entry => !entry.Featured).Select(static entry => entry.Id).Order(StringComparer.Ordinal), StringComparer.Ordinal);
        Assert.True((await All(reopened))[0].Featured, "The curated list comes first.");
        Assert.Equal([1, 2], told);
        Assert.False(reopened.Source.Bundled);
        Assert.False(reopened.IsStale);
        Assert.Equal(CatalogRefresher.Registry, reopened.Source.Address);
        Assert.Equal("\"v1\"", reopened.ETag);
        Assert.All(_registry.Requests, static request => Assert.Equal([CatalogRefresher.Registry], request.Scope.Origins));
        Assert.All(_registry.Requests, static request => Assert.Equal("GET", request.Method));
        Assert.Empty(_registry.Requests.SelectMany(static request => request.SecretHeaders));
        Assert.False(File.Exists(store.File + ".partial"));
    }

    [Fact]
    public async Task Once_kept_only_the_changes_are_asked_for_with_the_etag_and_an_unchanged_registry_keeps_the_catalog()
    {
        _registry.Serve(RegistryPages.Url(), 200, RegistryPages.Page(null, RegistryPages.Item("io.github.octo/one", "One.", server: RegistryPages.Remote("https://one.example.dev/mcp"))), ("ETag", "\"v1\""));
        _registry.Serve(RegistryPages.Since(Noon - CatalogRefresher.Overlap), request => string.Equals(ScriptedWeb.HeaderOf(request, "If-None-Match"), "\"v1\"", StringComparison.Ordinal)
            ? new ScriptedWeb.Answer(304, string.Empty, [])
            : new ScriptedWeb.Answer(500, "{}", []));
        var store = new CatalogStore(_folder.Path, _time);
        var refresher = new CatalogRefresher(_registry, store, _time);

        int first = await refresher.RefreshAsync(Ct);
        _time.Advance(TimeSpan.FromDays(2));
        int again = await refresher.RefreshAsync(Ct);

        Assert.Equal(first, again);
        Assert.Equal([RegistryPages.Url(), RegistryPages.Since(Noon - CatalogRefresher.Overlap)], _registry.Requests.Select(static request => request.Uri.AbsoluteUri), StringComparer.Ordinal);
        Assert.Equal([null, "\"v1\""], _registry.Requests.Select(static request => ScriptedWeb.HeaderOf(request, "If-None-Match")), StringComparer.Ordinal);
        Assert.Equal("io.github.octo/one", Assert.Single(await All(store), static entry => !entry.Featured).Id);
        Assert.False(store.IsStale);
    }

    [Fact]
    public async Task A_reading_of_changes_replaces_what_changed_drops_what_was_deleted_and_keeps_the_rest()
    {
        _registry.Serve(RegistryPages.Url(), 200, RegistryPages.Page(
            null,
            RegistryPages.Item("io.github.octo/one", "One.", server: RegistryPages.Remote("https://one.example.dev/mcp")),
            RegistryPages.Item("io.github.octo/two", "Two.", server: RegistryPages.Remote("https://two.example.dev/mcp")),
            RegistryPages.Item("io.github.octo/kept", "Kept.", server: RegistryPages.Remote("https://kept.example.dev/mcp"))));
        _registry.Serve(RegistryPages.Since(Noon - CatalogRefresher.Overlap), 200, RegistryPages.Page(
            null,
            RegistryPages.Item("io.github.octo/one", "One, better.", "2.0.0", RegistryPages.Remote("https://one.example.dev/mcp")),
            RegistryPages.Item("io.github.octo/two", "Two.", server: RegistryPages.Remote("https://two.example.dev/mcp"), status: "deleted"),
            RegistryPages.Item("io.github.octo/three", "Three.", server: RegistryPages.Remote("https://three.example.dev/mcp"))));
        var store = new CatalogStore(_folder.Path, _time);
        var refresher = new CatalogRefresher(_registry, store, _time);

        _ = await refresher.RefreshAsync(Ct);
        _time.Advance(TimeSpan.FromDays(1));
        _ = await refresher.RefreshAsync(Ct);
        var reopened = new CatalogStore(_folder.Path, _time);

        Assert.Equal(["io.github.octo/kept", "io.github.octo/one", "io.github.octo/three"], (await All(reopened)).Where(static entry => !entry.Featured).Select(static entry => entry.Id).Order(StringComparer.Ordinal), StringComparer.Ordinal);
        Assert.Equal(("One, better.", "2.0.0"), ((await reopened.FindAsync("io.github.octo/one", Ct))!.Description, (await reopened.FindAsync("io.github.octo/one", Ct))!.Version));
        Assert.Null(await reopened.FindAsync("io.github.octo/two", Ct));
        Assert.Equal(Noon + TimeSpan.FromDays(1), DateTimeOffset.Parse(reopened.Source.FetchedAt, System.Globalization.CultureInfo.InvariantCulture));
    }

    [Fact]
    public async Task A_refresh_that_fails_part_way_keeps_the_catalog_as_it_was_and_says_why()
    {
        _registry.Serve(RegistryPages.Url(), 200, RegistryPages.Page("p2", RegistryPages.Item("io.github.octo/one", "One.", server: RegistryPages.Remote("https://one.example.dev/mcp"))));
        _registry.Serve(RegistryPages.Url("p2"), 503, "{}");
        var store = new CatalogStore(_folder.Path, _time);
        int shipped = (await All(store)).Count;

        Ag1Exception failed = await Assert.ThrowsAsync<Ag1Exception>(() => new CatalogRefresher(_registry, store, _time).RefreshAsync(Ct));

        Assert.Equal(ErrorCodes.McpCatalogUnavailable, failed.Code);
        Assert.Equal("The directory could not be updated from the MCP registry (the registry answered 503), so the copy that came with AG1 Sharp is still shown.", failed.Message);
        Assert.True(store.Source.Bundled);
        Assert.Equal(shipped, (await All(store)).Count);
        Assert.Equal(failed.Message, store.Source.Note);
        Assert.False(File.Exists(store.File));
        Assert.False(File.Exists(store.File + ".partial"));
    }

    [Fact]
    public async Task A_page_larger_than_the_bound_is_refused()
    {
        _registry.Serve(RegistryPages.Url(), 200, "{\"servers\":[],\"padding\":\"" + new string('x', CatalogRefresher.MaxPageBytes) + "\"}");
        var store = new CatalogStore(_folder.Path, _time);
        int shipped = (await All(store)).Count;

        Ag1Exception failed = await Assert.ThrowsAsync<Ag1Exception>(() => new CatalogRefresher(_registry, store, _time).RefreshAsync(Ct));

        Assert.Contains("larger than 4 MiB", failed.Message, StringComparison.Ordinal);
        Assert.Equal(shipped, (await All(store)).Count);
    }

    [Fact]
    public async Task The_shipped_or_a_day_old_copy_is_due_a_fresh_one_is_not_and_a_failure_is_not_tried_again_for_six_hours()
    {
        _registry.Serve(RegistryPages.Url(), 503, "{}");
        var store = new CatalogStore(_folder.Path, _time);
        var refresher = new CatalogRefresher(_registry, store, _time);
        bool shipped = refresher.IsDue;

        _ = await Assert.ThrowsAsync<Ag1Exception>(() => refresher.RefreshAsync(Ct));
        bool afterFailure = refresher.IsDue;
        _time.Advance(CatalogRefresher.AfterFailure - TimeSpan.FromMinutes(1));
        bool almost = refresher.IsDue;
        _time.Advance(TimeSpan.FromMinutes(1));
        bool later = refresher.IsDue;

        _registry.Serve(RegistryPages.Url(), 200, RegistryPages.Page(null, RegistryPages.Item("io.github.octo/one", "One.", server: RegistryPages.Remote("https://one.example.dev/mcp"))));
        _ = await refresher.RefreshAsync(Ct);
        bool fresh = refresher.IsDue;
        _time.Advance(CatalogStore.MaxAge - TimeSpan.FromMinutes(1));
        bool almostStale = refresher.IsDue;
        _time.Advance(TimeSpan.FromMinutes(1));
        bool stale = refresher.IsDue;

        Assert.Equal((true, false, false, true), (shipped, afterFailure, almost, later));
        Assert.Equal((false, false, true), (fresh, almostStale, stale));
    }
}
