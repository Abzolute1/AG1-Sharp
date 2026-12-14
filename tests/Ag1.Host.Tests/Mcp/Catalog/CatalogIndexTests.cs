using System.Text;
using System.Text.Json;
using Ag1.Contracts.Ipc;
using Ag1.Host.Mcp.Catalog;
using Ag1.Host.Tests.Mcp.Catalog.Support;
using Microsoft.Extensions.Time.Testing;

namespace Ag1.Host.Tests.Mcp.Catalog;

/// <summary>
/// The directory as the Host holds it for 80,000 servers (2026-12-03, the coordinator's budget): a cache file of one record to a line
/// that is trusted only when its last line is there; a compact index in memory with every server searchable, whose rows read their
/// records from the file and notice a file that changed or disappeared under them; an index let go after some minutes unused and made
/// again when needed; and no reading started on its own offline.
/// </summary>
public sealed class CatalogIndexTests : IDisposable
{
    private static readonly DateTimeOffset Noon = new(2026, 12, 3, 12, 0, 0, TimeSpan.Zero);

    private readonly TestFolder _folder = new();
    private readonly FakeTimeProvider _time = new(Noon);

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public void Dispose() => _folder.Dispose();

    [Fact]
    public void A_cache_file_is_read_back_line_by_line_and_trusted_only_with_its_last_line_in_this_format()
    {
        string path = Path.Combine(_folder.Path, "registry.json");
        using (var writer = new CatalogFileWriter(path))
        {
            Add(writer, Item("io.github.octo/one", "One."), Item("io.github.octo/two", "Two,\nwith a line end in its text."));
            writer.Finish(CatalogRefresher.Registry, Noon, "\"v1\"");
        }

        var records = new List<(long Offset, string Text)>();
        CatalogFile.Each(path, 1 << 20, (offset, record) => records.Add((offset, Encoding.UTF8.GetString(record.Span))));
        string whole = File.ReadAllText(path);
        CatalogFileMeta meta = CatalogFile.Meta(path)!;

        Assert.Equal(2, records.Count);
        Assert.All(records, record => Assert.Equal(record.Text, Encoding.UTF8.GetString(CatalogFile.ReadAt(path, record.Offset, Encoding.UTF8.GetByteCount(record.Text)))));
        Assert.Equal((CatalogRefresher.Registry, Noon, "\"v1\"", new FileInfo(path).Length), (meta.Source, meta.FetchedAt, meta.ETag, meta.Length));
        using (JsonDocument document = JsonDocument.Parse(whole))
        {
            Assert.Equal(2, document.RootElement.GetProperty("servers").GetArrayLength());
        }

        File.WriteAllText(Path.Combine(_folder.Path, "cut.json"), whole[..whole.LastIndexOf("\n],", StringComparison.Ordinal)]);
        File.WriteAllText(Path.Combine(_folder.Path, "older.json"), whole.Replace("\"format\":2", "\"format\":1", StringComparison.Ordinal));
        File.WriteAllText(Path.Combine(_folder.Path, "first.json"), "{\"servers\":[],\"fetchedAt\":\"2026-12-03T12:00:00Z\",\"source\":\"x\"}");
        Assert.Null(CatalogFile.Meta(Path.Combine(_folder.Path, "cut.json")));
        Assert.Null(CatalogFile.Meta(Path.Combine(_folder.Path, "older.json")));
        Assert.Null(CatalogFile.Meta(Path.Combine(_folder.Path, "first.json")));
        Assert.Null(CatalogFile.Meta(Path.Combine(_folder.Path, "missing.json")));
    }

    [Fact]
    public async Task A_file_a_reading_did_not_finish_is_never_trusted_and_the_shipped_list_is_shown()
    {
        var store = new CatalogStore(_folder.Path, _time);
        Directory.CreateDirectory(Path.GetDirectoryName(store.File)!);
        using (var writer = new CatalogFileWriter(store.File))
        {
            Add(writer, Item("io.github.octo/half", "Written before a crash."));
        }

        CatalogIndex index = await store.IndexAsync(Ct);

        Assert.True(store.Source.Bundled);
        Assert.Null(index.Find("io.github.octo/half"));
        Assert.NotNull(index.Find("io.github.upstash/context7"));
    }

    [Fact]
    public async Task The_index_holds_every_server_searchable_and_a_shown_row_reads_its_record_from_the_file()
    {
        var store = new CatalogStore(_folder.Path, _time);
        WriteCache(store, Noon, Item("io.github.octo/zebra-tools", "Finds a rare striped animal."), Item("io.github.upstash/context7", "As the registry has it now.", "9.9.9"));

        CatalogIndex index = await store.IndexAsync(Ct);
        CatalogSelection zebra = CatalogSearch.Select(index, new McpCatalogListBody("striped"), Noon);
        CatalogEntry found = Assert.Single(store.TryEntries(index, zebra.Rows)!)!;
        CatalogEntry context7 = (await store.FindAsync("IO.GITHUB.UPSTASH/CONTEXT7", Ct))!;

        Assert.Equal(("io.github.octo/zebra-tools", "Finds a rare striped animal."), (found.Id, found.Description));
        Assert.Equal(("9.9.9", "As the registry has it now.", true), (context7.Version, context7.Description, context7.Featured));
        Assert.True(index.Row(index.Find("io.github.octo/zebra-tools")!.Value).Offset >= 0, "A registry server's record stays in the file.");
        Assert.True(index.Held(index.Find("io.github.upstash/context7")!.Value) is null, "A curated server the registry lists is read from the file too.");
        Assert.Equal("9.9.9", store.VersionOf("io.github.upstash/context7"));
        Assert.False(store.Source.Bundled);
    }

    [Fact]
    public async Task A_cache_file_replaced_under_the_index_is_noticed_and_the_index_made_again_from_the_new_one()
    {
        var store = new CatalogStore(_folder.Path, _time);
        WriteCache(store, Noon, Item("io.github.octo/one", "One, first."));
        CatalogIndex before = await store.IndexAsync(Ct);
        int row = before.Find("io.github.octo/one")!.Value;

        // Another Host on the same folder, or the owner, writes a different file in its place.
        WriteCache(store, Noon + TimeSpan.FromHours(1), Item("io.github.octo/a-longer-name-first", "Pushes every offset along."), Item("io.github.octo/one", "One, second."));

        IReadOnlyList<CatalogEntry?>? stale = store.TryEntries(before, [row]);
        CatalogEntry one = (await store.FindAsync("io.github.octo/one", Ct))!;
        CatalogIndex after = await store.IndexAsync(Ct);

        Assert.Null(stale);
        Assert.Equal("One, second.", one.Description);
        Assert.NotSame(before, after);
        Assert.NotNull(after.Find("io.github.octo/a-longer-name-first"));
        Assert.Equal(Noon + TimeSpan.FromHours(1), DateTimeOffset.Parse(store.Source.FetchedAt, System.Globalization.CultureInfo.InvariantCulture));
    }

    [Fact]
    public async Task A_cache_file_that_disappears_under_the_index_leaves_the_shipped_list_shown()
    {
        var store = new CatalogStore(_folder.Path, _time);
        WriteCache(store, Noon, Item("io.github.octo/one", "One."));
        CatalogIndex before = await store.IndexAsync(Ct);
        int row = before.Find("io.github.octo/one")!.Value;

        File.Delete(store.File);

        Assert.Null(store.TryEntries(before, [row]));
        Assert.Null(await store.FindAsync("io.github.octo/one", Ct));
        Assert.NotNull(await store.FindAsync("io.github.upstash/context7", Ct));
        Assert.True(store.Source.Bundled);
    }

    [Fact]
    public async Task The_index_is_let_go_after_five_minutes_unused_kept_while_used_and_made_again_when_needed()
    {
        var store = new CatalogStore(_folder.Path, _time);
        WriteCache(store, Noon, Item("io.github.octo/one", "One."));
        CatalogIndex first = await store.IndexAsync(Ct);

        _time.Advance(CatalogStore.Idle - TimeSpan.FromMinutes(1));
        _ = await store.IndexAsync(Ct);
        _time.Advance(TimeSpan.FromMinutes(1));
        CatalogIndex? used = store.Loaded;
        int count = store.Source.Count;
        _time.Advance(CatalogStore.Idle);
        await store.Watching.WaitAsync(Ct);
        CatalogIndex? idle = store.Loaded;
        McpCatalogSourceBody source = store.Source;
        CatalogIndex again = await store.IndexAsync(Ct);

        Assert.Same(first, used);
        Assert.Null(idle);
        Assert.Equal((count, false), (source.Count, source.Bundled));
        Assert.NotSame(first, again);
        Assert.NotNull(again.Find("io.github.octo/one"));
    }

    [Fact]
    public void Offline_or_over_a_metered_connection_no_reading_is_started_on_its_own()
    {
        var store = new CatalogStore(_folder.Path, _time);
        var web = new ScriptedWeb();

        var offline = new CatalogRefresher(web, store, _time, offline: true);
        var metered = new CatalogRefresher(web, store, _time, metered: static () => true);
        var free = new CatalogRefresher(web, store, _time, metered: static () => false);

        Assert.Equal((false, "AG1 Sharp is offline, so the directory is not updated from the MCP registry."), (offline.IsDue, offline.HeldBack));
        Assert.Equal((false, "This PC is on a metered connection, so the directory is not updated on its own. Refresh reads it now."), (metered.IsDue, metered.HeldBack));
        Assert.Equal((true, (string?)null), (free.IsDue, free.HeldBack));
    }

    private static string Item(string name, string description, string version = "1.0.0") =>
        RegistryPages.Item(name, description, version, RegistryPages.Remote("https://" + name.Replace('/', '-').Replace('.', '-') + ".example.dev/mcp"));

    private static void Add(CatalogFileWriter writer, params string[] items)
    {
        using JsonDocument page = JsonDocument.Parse(RegistryPages.Page(null, items));
        foreach (JsonElement record in page.RootElement.GetProperty("servers").EnumerateArray())
        {
            writer.Add(record);
        }
    }

    /// <summary>A whole cache file as a reading at <paramref name="fetched"/> keeps it, put in place as a refresh does.</summary>
    private static void WriteCache(CatalogStore store, DateTimeOffset fetched, params string[] items)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(store.File)!);
        string partial = store.File + ".test";
        using (var writer = new CatalogFileWriter(partial))
        {
            Add(writer, items);
            writer.Finish(CatalogRefresher.Registry, fetched, etag: null);
        }

        File.Move(partial, store.File, overwrite: true);
    }
}
