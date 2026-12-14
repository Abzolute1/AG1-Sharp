using Ag1.Contracts.Ipc;
using Ag1.Domain.Errors;
using Ag1.Domain.Providers;
using Ag1.Host.Tests.Egress.Support;
using Ag1.Host.Tests.Mcp.Catalog.Support;
using Ag1.Host.Tests.Providers.Support;
using Ag1.Host.Tests.Support;
using Ag1.Testing.Providers;

namespace Ag1.Host.Tests.Mcp.Catalog;

/// <summary>
/// The MCP catalog through the Host's pipe, as a Discover page uses it (2026-12-03): listed from the shipped snapshot; read again from the
/// registry only when the owner asks, which is announced; an entry added through <c>mcp.add</c>'s own question and tested at once, then
/// marked as added; the configured server turned off and on without being removed; the methods that change anything an owner's only.
/// </summary>
public sealed class CatalogIpcTests : IAsyncDisposable
{
    private const string Endpoint = "https://mcp.example.com/rpc";
    private static readonly TimeSpan Bound = TimeSpan.FromSeconds(60);

    private readonly FixtureServer _server = new();
    private readonly McpHttpServer _mcp = new();
    private readonly ScriptedWeb _registry = new();
    private readonly TestFolder _packages = new();

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public async ValueTask DisposeAsync()
    {
        _packages.Dispose();
        await _server.DisposeAsync();
    }

    [Fact]
    public async Task An_entry_is_found_added_through_the_owners_question_tested_at_once_marked_and_turned_off_and_on()
    {
        _registry.Serve(RegistryPages.Url(), 200, RegistryPages.Page(null, RegistryPages.Item("io.github.octo/echo", "Echoes what it is sent.", "2.1.0", RegistryPages.Remote(Endpoint), published: "2026-12-02T00:00:00Z")));
        await using HostBench bench = await StartAsync();
        TestClient owner = await bench.ConnectAsync();
        await owner.SubscribeAsync();

        McpCatalogPageBody shipped = await owner.CallAsync<McpCatalogListBody, McpCatalogPageBody>(McpCatalogMethods.List, new McpCatalogListBody()).WaitAsync(Bound, Ct);
        McpCatalogSourceBody refreshed = await owner.CallAsync<EmptyBody, McpCatalogSourceBody>(McpCatalogMethods.Refresh, new EmptyBody()).WaitAsync(Bound, Ct);
        await owner.WaitForAsync<McpCatalogSourceBody>(McpCatalogMethods.Changed, static source => !source.Bundled);
        McpCatalogDetailBody detail = await owner.CallAsync<McpCatalogShowBody, McpCatalogDetailBody>(McpCatalogMethods.Show, new McpCatalogShowBody("io.github.octo/echo")).WaitAsync(Bound, Ct);
        McpCatalogAddedBody added = await owner.CallAsync<McpCatalogAddBody, McpCatalogAddedBody>(McpCatalogMethods.Add, new McpCatalogAddBody("io.github.octo/echo", "remote-1")).WaitAsync(Bound, Ct);
        McpCatalogPageBody marked = await owner.CallAsync<McpCatalogListBody, McpCatalogPageBody>(McpCatalogMethods.List, new McpCatalogListBody("echo")).WaitAsync(Bound, Ct);
        McpListBody off = await owner.CallAsync<McpSwitchBody, McpListBody>(McpCatalogMethods.Switch, new McpSwitchBody("echo", On: false)).WaitAsync(Bound, Ct);
        McpListBody on = await owner.CallAsync<McpSwitchBody, McpListBody>(McpCatalogMethods.Switch, new McpSwitchBody("echo", On: true)).WaitAsync(Bound, Ct);

        Assert.True(shipped.Source.Bundled);
        Assert.True(shipped.Total > 1_000, "The whole curated list ships.");
        Assert.Equal((shipped.Total + 1, false, CatalogRefresherRegistry), (refreshed.Count, refreshed.Bundled, refreshed.Address));
        Assert.Equal(("Echo", "octo", Endpoint), (detail.Entry.Name, detail.Entry.Publisher, Assert.Single(detail.Options).Address));
        Assert.Equal(("echo", "http", "io.github.octo/echo", "2.1.0"), (added.Server.Name, added.Server.Transport, added.Server.CatalogId, added.Server.CatalogVersion));
        Assert.True(added.Test.Ok, added.Test.Summary);
        Assert.Equal([("echo", "unapproved")], added.Test.Tools.Select(static tool => (tool.Name, tool.State)));
        Assert.Equal("echo", Assert.Single(marked.Entries).Installed);
        Assert.True(Assert.Single(off.Servers).Off);
        Assert.False(Assert.Single(on.Servers).Off);
        Assert.Contains((await bench.EventsAsync()).OfType<Ag1.Contracts.Events.McpServerRegistered>(), static registered => string.Equals(registered.Name, "echo", StringComparison.Ordinal));
    }

    [Fact]
    public async Task Reading_the_catalog_is_open_and_changing_anything_is_an_owners_only()
    {
        await using HostBench bench = await StartAsync();
        TestClient automation = await bench.ConnectAsync(IpcProtocol.AutomationRole);

        McpCatalogPageBody listed = await automation.CallAsync<McpCatalogListBody, McpCatalogPageBody>(McpCatalogMethods.List, new McpCatalogListBody("context7")).WaitAsync(Bound, Ct);
        HostCallException refresh = await Assert.ThrowsAsync<HostCallException>(() => automation.CallAsync<EmptyBody, McpCatalogSourceBody>(McpCatalogMethods.Refresh, new EmptyBody()).WaitAsync(Bound, Ct));
        HostCallException add = await Assert.ThrowsAsync<HostCallException>(() => automation.CallAsync<McpCatalogAddBody, McpCatalogAddedBody>(McpCatalogMethods.Add, new McpCatalogAddBody("io.github.upstash/context7", "remote-1")).WaitAsync(Bound, Ct));
        HostCallException icon = await Assert.ThrowsAsync<HostCallException>(() => automation.CallAsync<McpCatalogIconBody, McpCatalogIconResultBody>(McpCatalogMethods.Icon, new McpCatalogIconBody("io.github.upstash/context7")).WaitAsync(Bound, Ct));

        Assert.Equal("io.github.upstash/context7", listed.Entries[0].Id);
        Assert.Equal((ErrorCodes.RoleNotPermitted.Value, ErrorCodes.RoleNotPermitted.Value, ErrorCodes.RoleNotPermitted.Value), (refresh.Code, add.Code, icon.Code));
        Assert.Empty(_registry.Requests);
    }

    [Fact]
    public async Task Opening_the_directory_reads_a_shipped_copy_once_and_a_failure_is_not_read_again_on_the_next_opening()
    {
        _registry.Serve(RegistryPages.Url(), 503, "{}");
        await using HostBench bench = await StartAsync();
        TestClient owner = await bench.ConnectAsync();
        await owner.SubscribeAsync();
        const string Said = "The directory could not be updated from the MCP registry (the registry answered 503), so the copy that came with AG1 Sharp is still shown.";

        McpCatalogSourceBody opened = await owner.CallAsync<McpCatalogRefreshBody, McpCatalogSourceBody>(McpCatalogMethods.Refresh, new McpCatalogRefreshBody(WhenStale: true)).WaitAsync(Bound, Ct);
        await owner.WaitForAsync<McpCatalogSourceBody>(McpCatalogMethods.Changed, static source => !source.Updating && string.Equals(source.Note, Said, StringComparison.Ordinal));
        McpCatalogSourceBody reopened = await owner.CallAsync<McpCatalogRefreshBody, McpCatalogSourceBody>(McpCatalogMethods.Refresh, new McpCatalogRefreshBody(WhenStale: true)).WaitAsync(Bound, Ct);
        int afterFailure = _registry.Requests.Count;
        HostCallException failed = await Assert.ThrowsAsync<HostCallException>(() => owner.CallAsync<McpCatalogRefreshBody, McpCatalogSourceBody>(McpCatalogMethods.Refresh, new McpCatalogRefreshBody()).WaitAsync(Bound, Ct));
        _registry.Serve(RegistryPages.Url(), 200, RegistryPages.Page(null, RegistryPages.Item("io.github.octo/echo", "Echoes.", server: RegistryPages.Remote(Endpoint))));
        McpCatalogSourceBody asked = await owner.CallAsync<McpCatalogRefreshBody, McpCatalogSourceBody>(McpCatalogMethods.Refresh, new McpCatalogRefreshBody()).WaitAsync(Bound, Ct);
        McpCatalogSourceBody fresh = await owner.CallAsync<McpCatalogRefreshBody, McpCatalogSourceBody>(McpCatalogMethods.Refresh, new McpCatalogRefreshBody(WhenStale: true)).WaitAsync(Bound, Ct);

        Assert.Equal((true, true), (opened.Bundled, opened.Updating));
        Assert.Equal((true, true, false), (reopened.Bundled, reopened.Stale, reopened.Updating));
        Assert.Equal(Said, reopened.Note);
        Assert.Equal(1, afterFailure);
        Assert.Equal(ErrorCodes.McpCatalogUnavailable.Value, failed.Code);
        Assert.Contains("(the registry answered 503)", failed.Message, StringComparison.Ordinal);
        Assert.Equal((false, false), (asked.Bundled, asked.Stale));
        Assert.Equal(asked, fresh);
        Assert.Equal(3, _registry.Requests.Count);
    }

    [Fact]
    public async Task The_reading_opening_starts_belongs_to_the_host_so_it_goes_on_when_the_window_closes_and_the_directory_answers_meanwhile()
    {
        var held = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        _registry.Held = held.Task;
        _registry.Serve(RegistryPages.Url(), 200, RegistryPages.Page(null, RegistryPages.Item("io.github.octo/echo", "Echoes.", server: RegistryPages.Remote(Endpoint))));
        await using HostBench bench = await StartAsync();
        TestClient watcher = await bench.ConnectAsync();
        await watcher.SubscribeAsync();
        McpCatalogSourceBody opened;
        McpCatalogPageBody meanwhile;
        await using (TestClient settings = await bench.ConnectAsync())
        {
            opened = await settings.CallAsync<McpCatalogRefreshBody, McpCatalogSourceBody>(McpCatalogMethods.Refresh, new McpCatalogRefreshBody(WhenStale: true)).WaitAsync(Bound, Ct);
            meanwhile = await settings.CallAsync<McpCatalogListBody, McpCatalogPageBody>(McpCatalogMethods.List, new McpCatalogListBody("context7")).WaitAsync(Bound, Ct);
        }

        held.SetResult();
        await watcher.WaitForAsync<McpCatalogSourceBody>(McpCatalogMethods.Changed, static source => !source.Bundled && !source.Updating);
        McpCatalogPageBody after = await watcher.CallAsync<McpCatalogListBody, McpCatalogPageBody>(McpCatalogMethods.List, new McpCatalogListBody("echo")).WaitAsync(Bound, Ct);

        Assert.True(opened.Updating, "Opening answers at once, while the registry has not answered.");
        Assert.Equal("io.github.upstash/context7", meanwhile.Entries[0].Id);
        Assert.Equal("io.github.octo/echo", Assert.Single(after.Entries).Id);
    }

    [Fact]
    public async Task Over_a_metered_connection_opening_the_directory_reads_nothing_and_says_why_and_the_button_still_reads()
    {
        _registry.Serve(RegistryPages.Url(), 200, RegistryPages.Page(null, RegistryPages.Item("io.github.octo/echo", "Echoes.", server: RegistryPages.Remote(Endpoint))));
        await using HostBench bench = await StartAsync(metered: true);
        TestClient owner = await bench.ConnectAsync();

        McpCatalogSourceBody opened = await owner.CallAsync<McpCatalogRefreshBody, McpCatalogSourceBody>(McpCatalogMethods.Refresh, new McpCatalogRefreshBody(WhenStale: true)).WaitAsync(Bound, Ct);
        int unasked = _registry.Requests.Count;
        McpCatalogSourceBody asked = await owner.CallAsync<McpCatalogRefreshBody, McpCatalogSourceBody>(McpCatalogMethods.Refresh, new McpCatalogRefreshBody()).WaitAsync(Bound, Ct);

        Assert.Equal((true, false), (opened.Bundled, opened.Updating));
        Assert.Equal("This PC is on a metered connection, so the directory is not updated on its own. Refresh reads it now.", opened.Note);
        Assert.Equal(0, unasked);
        Assert.False(asked.Bundled);
    }

    private static string CatalogRefresherRegistry => Ag1.Host.Mcp.Catalog.CatalogRefresher.Registry;

    private async Task<HostBench> StartAsync(bool metered = false)
    {
        _server.Respond(_mcp.Answer);
        var resolver = new ScriptedResolver();
        for (int answer = 0; answer < 64; answer++)
        {
            resolver.Answer("mcp.example.com", "93.184.215.14");
        }

        return await HostBench.StartAsync(offline: false, providers: new ProviderComposition(ProviderProfile.AnthropicDefault, resolver, new FixtureConnector(_server), Vault: null, [], Connect: new ConnectComposition(Egress: _registry, Packages: _packages.Path, Metered: () => metered)));
    }
}
