using Ag1.Contracts.Ipc;
using Ag1.Desktop.Presentation.Pages;
using Ag1.Desktop.Tests.Support;

namespace Ag1.Desktop.Tests.Pages;

/// <summary>
/// MCP servers → Discover against a scripted Host speaking the methods of 2026-12-03 (<c>mcp.catalog.*</c>, <c>mcp.switch</c>): the
/// directory a page at a time, searched and reviewed, an addition and its test said plainly, a choice not available shown with the Host's
/// reason. GitHub's page has its own tests (<see cref="GitHubConnectionTests"/>).
/// </summary>
public sealed class ConnectionsHostTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static McpCatalogEntryBody Entry(string id, string name, string? installed = null) =>
        new(id, name, "Does " + name, "upstash", "4.9.3", name[..2], Local: true, Remote: true, CredentialsRequired: true, installed);

    private static McpCatalogPageBody Page(IReadOnlyList<McpCatalogEntryBody> entries, int total, string? next) =>
        new(entries, [], total, new McpCatalogSourceBody("Official MCP registry", "https://registry.modelcontextprotocol.io", "2026-12-03T13:20:00Z", Bundled: false, 248), [new("all", "All categories", 248), new("local", "On this PC", 120)], next);

    [Fact]
    public async Task The_directory_is_read_a_page_at_a_time_searched_and_said_as_the_board_writes_it()
    {
        var host = new SampleSettingsCalls();
        host.On<McpCatalogListBody, McpCatalogPageBody>(McpCatalogMethods.List, body => body.Cursor is null
            ? Page([Entry("c7", "Context7"), Entry("cd", "Chrome DevTools", installed: "chrome-devtools")], 3, "p2")
            : Page([Entry("md", "Markitdown")], 3, null));
        var page = new McpCatalogViewModel(host, new InlineUi());

        await page.LoadAsync(Ct);

        Assert.True(page.IsReady);
        Assert.Equal(["Context7", "Chrome DevTools"], page.Entries.Select(static entry => entry.Name), StringComparer.Ordinal);
        Assert.StartsWith("Directory · 248 servers · updated from the MCP registry ", page.SourceLine, StringComparison.Ordinal);
        Assert.Equal("Show 1 more", page.MoreWords);
        Assert.Equal(["upstash", "Remote or on this PC", "Needs a key", string.Empty, string.Empty], McpCatalogViewModel.Meta(page.Entries[0]), StringComparer.Ordinal);
        Assert.Equal("chrome-devtools", page.Entries[1].Installed);

        await page.MoreAsync(Ct);
        Assert.Equal(3, page.Entries.Count);
        Assert.Equal(string.Empty, page.MoreWords);

        await page.SearchAsync("  docs ", McpCatalogCategories.Local, Ct);
        Assert.Contains((McpCatalogMethods.List, (object)new McpCatalogListBody("docs", "local", null, McpCatalogViewModel.PageSize)), host.Sent);
    }

    [Fact]
    public async Task A_reviewed_server_is_added_with_its_choices_and_its_test_is_said_plainly()
    {
        var host = new SampleSettingsCalls();
        McpCatalogAccessBody contained = new("contained", "Sandbox, no internet", "Can read and write the session's folder only.", Available: true, Recommended: true);
        McpCatalogAccessBody internet = new("internet", "Sandbox with internet", "Can reach the hosts it declares.", Available: false, Why: "Not in this version of AG1 Sharp.");
        var option = new McpCatalogOptionBody("npm", "package", "On this PC", "Runs with Node.", Supported: true, [contained, internet], [new McpCatalogInputBody("API key", "text", Required: true, Secret: true)]);
        host.On<McpCatalogListBody, McpCatalogPageBody>(McpCatalogMethods.List, _ => Page([Entry("c7", "Context7")], 1, null))
            .On<McpCatalogShowBody, McpCatalogDetailBody>(McpCatalogMethods.Show, body => new McpCatalogDetailBody(Entry(body.Id, "Context7"), "Gives the agent documentation.", [option], ["resolve-library-id", "get-library-docs"], "2 tools, read only", "Review it first."))
            .On<McpCatalogAddBody, McpCatalogAddedBody>(McpCatalogMethods.Add, body => new McpCatalogAddedBody(
                new McpServerBody("context7", "stdio", Enabled: true, "digest", [], CatalogId: body.Id),
                new McpTestResultBody("context7", Ok: true, "Answered.", [new McpCatalogToolBody("resolve-library-id", "Finds a library", "{}", "d1", "new"), new McpCatalogToolBody("get-library-docs", "Reads its documentation", "{}", "d2", "new")], 10, 5, string.Empty)));
        var page = new McpCatalogViewModel(host, new InlineUi());
        await page.LoadAsync(Ct);

        await page.ReviewAsync(page.Entries[0], Ct);
        Assert.Equal("Context7", page.Open!.Entry.Name);
        Assert.Equal(("Not in this version of AG1 Sharp.", false), (page.Open.Options[0].Access[1].Why, page.Open.Options[0].Access[1].Available));

        var values = new Dictionary<string, string>(StringComparer.Ordinal) { ["API key"] = "secret-value-0123" };
        Assert.True(await page.AddAsync("npm", "contained", values, Ct));

        (string method, object body) = host.Sent.Last(static sent => string.Equals(sent.Method, McpCatalogMethods.Add, StringComparison.Ordinal));
        var added = (McpCatalogAddBody)body;
        Assert.Equal(("c7", "npm", "contained", "secret-value-0123"), (added.Id, added.Option, added.Access, added.Values!["API key"]));
        Assert.Equal("Context7 is added and answered its test with 2 tools. Approve the tools you want the agent to use under Installed.", page.Note);
        Assert.Equal(McpCatalogMethods.Add, method);
    }

    [Fact]
    public async Task A_refused_addition_or_a_failed_test_is_said_in_plain_words()
    {
        var host = new SampleSettingsCalls();
        host.On<McpCatalogListBody, McpCatalogPageBody>(McpCatalogMethods.List, _ => Page([Entry("c7", "Context7")], 1, null))
            .On<McpCatalogShowBody, McpCatalogDetailBody>(McpCatalogMethods.Show, body => new McpCatalogDetailBody(Entry(body.Id, "Context7"), "About.", [], [], string.Empty, string.Empty))
            .Refuse(McpCatalogMethods.Add, "You denied adding Context7");
        var page = new McpCatalogViewModel(host, new InlineUi());
        await page.LoadAsync(Ct);
        await page.ReviewAsync(page.Entries[0], Ct);

        Assert.False(await page.AddAsync("remote", null, new Dictionary<string, string>(StringComparer.Ordinal), Ct));
        Assert.Equal("You denied adding Context7.", page.Note);

        var failed = new McpCatalogAddedBody(new McpServerBody("context7", "http", Enabled: true, "d", []), new McpTestResultBody("context7", Ok: false, "It did not answer.", [], 0, 0, string.Empty, FailedAt: "start and handshake"));
        Assert.Equal("Context7 is added, but its test failed at start and handshake: It did not answer.", McpCatalogViewModel.AddedWords("Context7", failed));
    }

    [Fact]
    public async Task A_server_is_turned_off_and_on_with_mcp_switch()
    {
        var host = new SampleSettingsCalls();
        host.On<McpSwitchBody, McpListBody>(McpCatalogMethods.Switch, _ => new McpListBody([]));
        var page = new McpCatalogViewModel(host, new InlineUi());

        Assert.True(await page.SwitchAsync("context7", on: false, Ct));

        Assert.Contains((McpCatalogMethods.Switch, (object)new McpSwitchBody("context7", false)), host.Sent);
        Assert.Equal("context7 is off. Nothing starts it until you turn it on.", page.Note);
    }
}
