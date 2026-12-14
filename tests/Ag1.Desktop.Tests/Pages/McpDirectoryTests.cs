using Ag1.Contracts.Ipc;
using Ag1.Desktop.Presentation.Pages;
using Ag1.Desktop.Tests.Support;

namespace Ag1.Desktop.Tests.Pages;

/// <summary>
/// MCP servers → Discover as the owner asked on 2026-12-03 ("an entire searchable catalog", "the real icons"): the directory's line in
/// words that read naturally, shipped or updated, and while a reading runs; what helps to choose under a name, never a version; the
/// registry read on opening only when the Host says the copy is old, the rows staying, a failure said once; each row's logo asked once,
/// a few at a time, and only pixels of the right size taken; initials until then.
/// </summary>
public sealed class McpDirectoryTests
{
    private const string Read = "2026-12-03T13:00:00Z";

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Theory]
    [InlineData(true, false, 0, "2026-12-03T18:00:00Z", "shipped with AG1 Sharp, as of today")]
    [InlineData(true, false, 0, "2026-12-04T09:00:00Z", "shipped with AG1 Sharp, as of yesterday")]
    [InlineData(true, false, 0, "2026-12-10T09:00:00Z", "shipped with AG1 Sharp, as of 3 Dec")]
    [InlineData(true, false, 0, "2027-01-10T09:00:00Z", "shipped with AG1 Sharp, as of 3 Dec 2026")]
    [InlineData(false, false, 0, "2026-12-03T18:00:00Z", "updated from the MCP registry today at 13:00")]
    [InlineData(false, false, 0, "2026-12-04T09:00:00Z", "updated from the MCP registry yesterday at 13:00")]
    [InlineData(false, false, 0, "2026-12-10T09:00:00Z", "updated from the MCP registry on 3 Dec")]
    [InlineData(true, true, 0, "2026-12-10T09:00:00Z", "updating from the MCP registry")]
    [InlineData(false, true, 12_000, "2026-12-10T09:00:00Z", "updating from the MCP registry, 12,000 read so far")]
    public void The_directorys_line_says_where_the_copy_came_from_and_when_in_plain_words(bool bundled, bool updating, int progress, string now, string said)
    {
        var source = new McpCatalogSourceBody("Snapshot", "https://registry.modelcontextprotocol.io", Read, bundled, 1_142, Progress: progress);

        Assert.Equal(said, McpCatalogViewModel.Origin(source, updating, DateTimeOffset.Parse(now, System.Globalization.CultureInfo.InvariantCulture)));
    }

    [Theory]
    [InlineData(0, "")]
    [InlineData(1, "1 star")]
    [InlineData(950, "950 stars")]
    [InlineData(12_345, "12.3k stars")]
    [InlineData(99_999, "99.9k stars")]
    [InlineData(199_646, "199k stars")]
    public void Stars_are_said_briefly(int stars, string said) => Assert.Equal(said, McpCatalogViewModel.Stars(stars));

    [Fact]
    public void Under_a_name_is_what_helps_to_choose_and_never_its_version()
    {
        var entry = new McpCatalogEntryBody("microsoft/markitdown", "markitdown", "Converts files.", "microsoft", "0.0.1-seed", "MA", Local: true, Remote: false, CredentialsRequired: false, Deprecated: true, Featured: true, Stars: 199_646);

        Assert.Equal(["microsoft", "On this PC", string.Empty, "199k stars", "No longer maintained"], McpCatalogViewModel.Meta(entry), StringComparer.Ordinal);
    }

    [Fact]
    public async Task Opening_asks_the_Host_to_read_only_when_its_copy_is_old_and_shows_the_rows_again_when_it_was_read()
    {
        string fetched = Read;
        var host = new SampleSettingsCalls();
        host.On<McpCatalogListBody, McpCatalogPageBody>(McpCatalogMethods.List, _ => Page(fetched, bundled: string.Equals(fetched, Read, StringComparison.Ordinal)))
            .On<McpCatalogRefreshBody, McpCatalogSourceBody>(McpCatalogMethods.Refresh, _ => Source(fetched = "2026-12-03T19:00:00Z", bundled: false));
        var page = new McpCatalogViewModel(host, new InlineUi());

        await page.OpenAsync(Ct);
        await page.OpenAsync(Ct);

        Assert.Equal(
            [McpCatalogMethods.List, McpCatalogMethods.Refresh, McpCatalogMethods.List, McpCatalogMethods.List, McpCatalogMethods.Refresh],
            host.Sent.Select(static sent => sent.Method),
            StringComparer.Ordinal);
        Assert.All(host.Sent.Where(static sent => sent.Body is McpCatalogRefreshBody), static sent => Assert.True(((McpCatalogRefreshBody)sent.Body).WhenStale));
        Assert.False(page.Source!.Bundled);
        Assert.False(page.IsUpdating);
        Assert.Equal(string.Empty, page.Note);
    }

    [Fact]
    public async Task A_reading_that_failed_is_said_once_and_the_rows_stay()
    {
        const string Words = "The directory could not be updated from the MCP registry (the registry answered 503), so the copy that came with AG1 Sharp is still shown.";
        var host = new SampleSettingsCalls();
        host.On<McpCatalogListBody, McpCatalogPageBody>(McpCatalogMethods.List, _ => Page(Read, bundled: true))
            .On<McpCatalogRefreshBody, McpCatalogSourceBody>(McpCatalogMethods.Refresh, _ => Source(Read, bundled: true) with { Updating = true });
        var page = new McpCatalogViewModel(host, new InlineUi());

        await page.OpenAsync(Ct);
        bool during = page.IsUpdating;
        page.OnEvent(Changed(Source(Read, bundled: true) with { Note = Words }));

        Assert.True(during, "The Host answers at once and reads on its own.");
        Assert.Equal(Words, page.Note);
        Assert.Equal(["io.github.upstash/context7"], page.Entries.Select(static entry => entry.Id), StringComparer.Ordinal);
        Assert.False(page.IsUpdating);
    }

    [Fact]
    public async Task An_old_copy_the_Host_does_not_read_on_a_metered_connection_says_why()
    {
        const string Words = "This PC is on a metered connection, so the directory is not updated on its own. Refresh reads it now.";
        var host = new SampleSettingsCalls();
        host.On<McpCatalogListBody, McpCatalogPageBody>(McpCatalogMethods.List, _ => Page(Read, bundled: true))
            .On<McpCatalogRefreshBody, McpCatalogSourceBody>(McpCatalogMethods.Refresh, _ => Source(Read, bundled: true) with { Note = Words });
        var page = new McpCatalogViewModel(host, new InlineUi());

        await page.OpenAsync(Ct);

        Assert.Equal(Words, page.Note);
        Assert.False(page.IsUpdating);
        Assert.Single(host.Sent, static sent => string.Equals(sent.Method, McpCatalogMethods.List, StringComparison.Ordinal));
    }

    [Fact]
    public async Task A_window_that_may_not_change_anything_does_not_ask_for_a_reading()
    {
        var host = new SampleSettingsCalls(owner: false);
        host.On<McpCatalogListBody, McpCatalogPageBody>(McpCatalogMethods.List, _ => Page(Read, bundled: true));
        var page = new McpCatalogViewModel(host, new InlineUi());

        await page.OpenAsync(Ct);

        Assert.DoesNotContain(host.Sent, static sent => string.Equals(sent.Method, McpCatalogMethods.Refresh, StringComparison.Ordinal));
    }

    [Fact]
    public async Task While_the_Host_reads_only_the_line_changes_and_its_end_shows_the_rows_again()
    {
        var host = new SampleSettingsCalls();
        host.On<McpCatalogListBody, McpCatalogPageBody>(McpCatalogMethods.List, _ => Page(Read, bundled: true));
        var page = new McpCatalogViewModel(host, new InlineUi());
        await page.LoadAsync(Ct);

        page.OnEvent(Changed(Source(Read, bundled: true) with { Updating = true, Progress = 4_000 }));
        string during = page.SourceLine;
        int listedDuring = host.Sent.Count;
        page.OnEvent(Changed(Source("2026-12-03T19:00:00Z", bundled: false)));

        Assert.Equal("Directory · 1,142 servers · updating from the MCP registry, 4,000 read so far", during);
        Assert.Equal(1, listedDuring);
        Assert.False(page.IsUpdating);
        Assert.Equal(2, host.Sent.Count(static sent => string.Equals(sent.Method, McpCatalogMethods.List, StringComparison.Ordinal)));
    }

    [Fact]
    public void A_logo_is_asked_once_a_few_at_a_time_and_only_pixels_of_its_size_are_taken()
    {
        var asked = new List<(string Id, string Theme)>();
        var answers = new Dictionary<string, TaskCompletionSource<McpCatalogIconResultBody>>(StringComparer.Ordinal);
        var logos = new CatalogLogos(
            (id, theme, _) =>
            {
                asked.Add((id, theme));
                var answer = new TaskCompletionSource<McpCatalogIconResultBody>();
                answers[id + "/" + theme] = answer;
                return answer.Task;
            },
            new InlineUi());
        int arrived = 0;
        logos.Arrived += (_, _) => arrived++;

        foreach (string id in new[] { "a", "b", "c", "d", "e", "a" })
        {
            logos.Want(id, McpCatalogThemes.Dark);
        }

        int atOnce = asked.Count;
        answers["a/dark"].SetResult(new McpCatalogIconResultBody("a", Convert.ToBase64String(new byte[4 * 4 * 4]), 4, "record"));
        answers["b/dark"].SetResult(new McpCatalogIconResultBody("b", Convert.ToBase64String(new byte[10]), 4, "record"));
        answers["c/dark"].SetResult(new McpCatalogIconResultBody("c", "not base64!", 4, "record"));
        answers["d/dark"].SetException(new HostCallException("AG1-TEST-001", "Gone."));
        logos.Want("a", McpCatalogThemes.Light);

        Assert.Equal(CatalogLogos.MostAtOnce, atOnce);
        Assert.Equal(["a", "b", "c", "d", "e", "a"], asked.Select(static ask => ask.Id), StringComparer.Ordinal);
        Assert.Equal(McpCatalogThemes.Light, asked[^1].Theme);
        Assert.Equal(1, arrived);
        Assert.Null(logos.Of("a"));
        Assert.Null(logos.Of("b"));
        Assert.Null(logos.Of("c"));
    }

    [Fact]
    public void A_logo_that_fills_its_square_fills_the_tile_and_a_mark_on_a_clear_ground_does_not()
    {
        byte[] opaque = [.. Enumerable.Repeat((byte)255, 4 * 4 * 4)];
        byte[] clear = (byte[])opaque.Clone();
        clear[3] = 0;

        Assert.True(new CatalogLogo(opaque, 4).FillsSquare);
        Assert.False(new CatalogLogo(clear, 4).FillsSquare);
        Assert.False(new CatalogLogo(opaque, 5).FillsSquare);
        Assert.Null(CatalogLogos.From(Convert.ToBase64String(opaque), 0));
        Assert.Null(CatalogLogos.From(null, 4));
        Assert.NotNull(CatalogLogos.From(Convert.ToBase64String(opaque), 4));
    }

    [Theory]
    [InlineData("context7", "CO")]
    [InlineData("chrome-devtools", "CD")]
    [InlineData("my_server.x", "MS")]
    [InlineData("x", "X")]
    [InlineData("--", "?")]
    public void An_added_server_shows_its_initials_until_its_logo_arrives(string name, string initials) =>
        Assert.Equal(initials, new McpServerRow(new McpServerBody(name, "stdio", Enabled: true, "digest", [])).Initials);

    private static McpCatalogSourceBody Source(string fetched, bool bundled) =>
        new(bundled ? "Snapshot shipped with AG1 Sharp" : "Official MCP registry", "https://registry.modelcontextprotocol.io", fetched, bundled, 1_142, Stale: bundled);

    private static McpCatalogPageBody Page(string fetched, bool bundled) =>
        new([new McpCatalogEntryBody("io.github.upstash/context7", "Context7", "Docs.", "upstash", "4.9.3", "CO", Local: true, Remote: true, CredentialsRequired: false, Featured: true, Stars: 65_830)], [], 1_142, Source(fetched, bundled), [new("all", "All servers", 1_142)]);

    private static Envelope Changed(McpCatalogSourceBody source) => new(EnvelopeKind.Event, 0, McpCatalogMethods.Changed, IpcBody.Encode(source));
}
