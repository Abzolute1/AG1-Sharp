using System.Globalization;
using Ag1.Contracts.Ipc;
using Ag1.Domain.Errors;
using Ag1.Domain.Ids;
using Ag1.Domain.Mcp;
using Ag1.Host.Mcp;
using Ag1.Host.Tests.Support;
using Ag1.Mcp.Trust;
using Ag1.Testing.Models;

namespace Ag1.Host.Tests.Mcp;

/// <summary>
/// Setting a server up and what it may say (audit 2026-12-02 T3, T10, item 6, item 7), against the real Host and contained fixture:
/// <c>mcp.test</c> reports in words; a search that names no server starts none; a changed tool list is listed again; tools whose
/// name or size AG1 Sharp does not take are refused; stderr reaches the owner and never the model; and what a second call to a live
/// server costs against the start, listing and end that every call cost before.
/// </summary>
public sealed class McpSetupTests
{
    private static readonly TimeSpan Bound = TimeSpan.FromSeconds(90);

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static string Fixture => Path.Combine(AppContext.BaseDirectory, "probe", "ag1s-mcpfixture.exe");

    [Fact]
    public async Task A_test_starts_the_server_apart_lists_its_tools_ends_it_and_says_how_it_went()
    {
        await using HostBench bench = await HostBench.StartAsync();
        (TestClient owner, WorkspaceId workspace, _) = await McpCatalogTests.RegisterAsync(bench, Fixture, "benign", "--stderr", "64");
        _ = await McpCatalogTests.ApproveAsync(owner, workspace, "echo", "allow", "read");

        McpTestResultBody tested = await owner.CallAsync<McpTestBody, McpTestResultBody>(UiMethods.McpTest, new McpTestBody("fixture", workspace)).WaitAsync(Bound, Ct);
        McpTestResultBody noWorkspace = await owner.CallAsync<McpTestBody, McpTestResultBody>(UiMethods.McpTest, new McpTestBody("fixture")).WaitAsync(Bound, Ct);
        McpTestResultBody unknown = await owner.CallAsync<McpTestBody, McpTestResultBody>(UiMethods.McpTest, new McpTestBody("nobody", workspace)).WaitAsync(Bound, Ct);

        Assert.True(tested.Ok, tested.Summary);
        Assert.Equal(("2025-11-25", "ag1s-mcpfixture", "1"), (tested.Revision, tested.ServerName, tested.ServerVersion));
        Assert.Equal([("echo", "approved"), ("add", "unapproved")], tested.Tools.Select(static tool => (tool.Name, tool.State)));
        Assert.Contains("contained in T1", tested.Summary, StringComparison.Ordinal);
        Assert.Contains("listed 2 tools", tested.Summary, StringComparison.Ordinal);
        Assert.Contains("1 approved", tested.Summary, StringComparison.Ordinal);
        Assert.Contains("fixture diagnostics", tested.Stderr, StringComparison.Ordinal);
        Assert.Equal((false, "start", ErrorCodes.McpRegistrationInvalid.Value), (noWorkspace.Ok, noWorkspace.FailedAt, noWorkspace.ErrorCode));
        Assert.Equal((false, "registration", ErrorCodes.McpServerUnavailable.Value), (unknown.Ok, unknown.FailedAt, unknown.ErrorCode));
        Assert.Empty(bench.Mcp.Live.Sessions);
    }

    [Fact]
    public async Task A_search_that_names_no_server_starts_none_and_answers_from_the_catalog_listed_last()
    {
        await using HostBench bench = await HostBench.StartAsync();
        (TestClient owner, WorkspaceId workspace, _) = await McpCatalogTests.RegisterAsync(bench, Fixture, "benign");
        _ = await McpCatalogTests.ApproveAsync(owner, workspace, "echo", "allow", "read");
        _ = await owner.CallAsync<McpRegisterBody, McpServerBody>(UiMethods.McpAdd, new McpRegisterBody(new McpStdioBody("other", Fixture, ["benign"])));
        int before = await McpLiveSessionTests.LaunchesAsync(bench);
        SessionMcpServers servers = bench.Mcp.Live.Open(new SessionId(51));

        IReadOnlyList<McpServerListing> all = await servers.SearchAsync(servers.SessionId, workspace, null, Ct).WaitAsync(Bound, Ct);

        Assert.Equal(before, await McpLiveSessionTests.LaunchesAsync(bench));
        McpServerListing fixture = Assert.Single(all, static listing => string.Equals(listing.Server, "fixture", StringComparison.Ordinal));
        Assert.Equal(("echo", true, 1), (Assert.Single(fixture.Tools).Name, fixture.Cached, fixture.Awaiting));
        McpServerListing other = Assert.Single(all, static listing => string.Equals(listing.Server, "other", StringComparison.Ordinal));
        Assert.Contains("not listed yet: search it by name", other.Skipped, StringComparison.Ordinal);
        Assert.Empty(servers.Servers);
    }

    [Fact]
    public async Task A_server_that_announces_a_changed_tool_list_is_listed_again_before_its_next_use()
    {
        await using HostBench bench = await HostBench.StartAsync();
        (TestClient owner, WorkspaceId workspace, _) = await McpCatalogTests.RegisterAsync(bench, Fixture, "benign", "--list-changed");
        _ = await McpCatalogTests.ApproveAsync(owner, workspace, "grow", "allow", "read");
        SessionMcpServers servers = bench.Mcp.Live.Open(new SessionId(52));
        McpServerListing first = Assert.Single(await servers.SearchAsync(servers.SessionId, workspace, "fixture", Ct).WaitAsync(Bound, Ct));
        McpGrant grow = (await servers.FindAsync("fixture", "grow", Ct))!;

        _ = await servers.CallAsync(new OperationId(1), servers.SessionId, workspace, grow, "{}"u8.ToArray(), Ct).WaitAsync(Bound, Ct);
        McpServerListing second = Assert.Single(await servers.SearchAsync(servers.SessionId, workspace, "fixture", Ct).WaitAsync(Bound, Ct));

        Assert.Equal((2, 3), (first.Awaiting, second.Awaiting));
        Assert.Contains(servers.Servers["fixture"].CachedTools(Sha256(await owner.CallAsync<EmptyBody, McpListBody>(UiMethods.McpList, new EmptyBody())))!, static tool => string.Equals(tool.Name, "grown", StringComparison.Ordinal));
        Assert.Equal(1, servers.Servers["fixture"].Starts);
    }

    [Fact]
    public async Task Tools_whose_name_could_draw_a_line_or_whose_description_is_too_long_are_refused_and_cannot_be_approved()
    {
        await using HostBench bench = await HostBench.StartAsync();
        (TestClient owner, WorkspaceId workspace, _) = await McpCatalogTests.RegisterAsync(bench, Fixture, "benign", "--bad-tools");

        McpCatalogBody catalog = await McpCatalogTests.ToolsAsync(owner, workspace);
        HostCallException refused = await Assert.ThrowsAsync<HostCallException>(() => McpCatalogTests.ApproveAsync(owner, workspace, "long", "allow", "read"));
        SessionMcpServers servers = bench.Mcp.Live.Open(new SessionId(53));
        McpServerListing listed = Assert.Single(await servers.SearchAsync(servers.SessionId, workspace, "fixture", Ct).WaitAsync(Bound, Ct));

        Assert.Equal(["unapproved", "unapproved", "refused", "refused"], catalog.Tools.Select(static tool => tool.State), StringComparer.Ordinal);
        Assert.Equal(ErrorCodes.McpTrustInvalid.Value, refused.Code);
        Assert.Equal((2, 2), (listed.Refused, listed.Awaiting));
    }

    [Fact]
    public async Task A_live_servers_stderr_reaches_the_owner_and_never_the_model()
    {
        await using HostBench bench = await HostBench.StartAsync();
        (TestClient owner, WorkspaceId workspace, _) = await McpCatalogTests.RegisterAsync(bench, Fixture, "benign", "--stderr", "200");
        _ = await McpCatalogTests.ApproveAsync(owner, workspace, "echo", "allow", "read");
        SessionInfoBody session = await owner.CreateSessionAsync(workspace, HostBench.Script(McpLiveSessionTests.Call("c1", "echo", "{\"text\":\"quiet\"}"), ModelScript.Say("Done.")));
        _ = await owner.PromptAsync(session.SessionId, "Echo.").WaitAsync(Bound, Ct);

        McpStderrResultBody stderr = await owner.CallAsync<McpStderrBody, McpStderrResultBody>(UiMethods.McpStderr, new McpStderrBody("fixture")).WaitAsync(Bound, Ct);

        McpStderrEntryBody entry = Assert.Single(stderr.Entries);
        Assert.Equal(session.SessionId, entry.SessionId);
        Assert.Contains("fixture diagnostics", entry.Text, StringComparison.Ordinal);
        Assert.Equal(["quiet"], await McpLiveSessionTests.TextsAsync(bench));
        Assert.DoesNotContain((await bench.EventsAsync()).Select(static payload => payload.ToString()), static text => text!.Contains("fixture diagnostics", StringComparison.Ordinal));
    }

    [Fact]
    public async Task A_second_call_to_a_live_server_costs_a_call_where_every_call_cost_a_start_listing_and_end_before()
    {
        await using HostBench bench = await HostBench.StartAsync();
        (TestClient owner, WorkspaceId workspace, _) = await McpCatalogTests.RegisterAsync(bench, Fixture, "benign");
        _ = await McpCatalogTests.ApproveAsync(owner, workspace, "echo", "allow", "read");
        SessionMcpServers servers = bench.Mcp.Live.Open(new SessionId(54));
        McpGrant echo = (await servers.FindAsync("fixture", "echo", Ct))!;
        McpServerDefinition definition = McpRegistry.DefinitionOf(Assert.Single(await bench.Reader.ListMcpServersAsync(Ct)));
        TimeProvider clock = TimeProvider.System;

        // Before: each call started the server, shook hands, listed its tools, called and ended it.
        long began = clock.GetTimestamp();
        McpConnection once = await bench.Mcp.Live.Connector.ConnectAsync(definition, workspace, new SessionId(55), Ct).WaitAsync(Bound, Ct);
        await using (once)
        {
            _ = await once.Client.ListToolsAsync(Ct).WaitAsync(Bound, Ct);
            _ = await once.Client.CallToolAsync("echo", "{\"text\":\"before\"}"u8.ToArray(), null, Ct).WaitAsync(Bound, Ct);
        }

        TimeSpan before = clock.GetElapsedTime(began);
        long first = clock.GetTimestamp();
        _ = await servers.CallAsync(new OperationId(1), servers.SessionId, workspace, echo, "{\"text\":\"first\"}"u8.ToArray(), Ct).WaitAsync(Bound, Ct);
        TimeSpan firstCall = clock.GetElapsedTime(first);
        long second = clock.GetTimestamp();
        _ = await servers.CallAsync(new OperationId(2), servers.SessionId, workspace, echo, "{\"text\":\"second\"}"u8.ToArray(), Ct).WaitAsync(Bound, Ct);
        TimeSpan secondCall = clock.GetElapsedTime(second);

        string measured = string.Create(CultureInfo.InvariantCulture, $"per call before: {before.TotalMilliseconds:0} ms; first call on a live server: {firstCall.TotalMilliseconds:0} ms; second call: {secondCall.TotalMilliseconds:0} ms");
        TestContext.Current.TestOutputHelper?.WriteLine(measured);
        TestContext.Current.SendDiagnosticMessage(measured);
        Assert.True(secondCall < before, measured);
        Assert.Equal(1, servers.Servers["fixture"].Starts);
    }

    private static Domain.Primitives.Sha256Digest Sha256(McpListBody listed) =>
        Domain.Primitives.Sha256Digest.Parse(Assert.Single(listed.Servers).IdentityDigest);
}
