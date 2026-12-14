using Ag1.Contracts.Events;
using Ag1.Contracts.Ipc;
using Ag1.Domain.Containment;
using Ag1.Domain.Errors;
using Ag1.Domain.Ids;
using Ag1.Domain.Mcp;
using Ag1.Host.Mcp;
using Ag1.Host.Tests.Support;

namespace Ag1.Host.Tests.Mcp;

/// <summary>
/// The MCP servers as a session's Kernel reaches them (P7.4 contract 5, AC-7.03, AC-7.04; plan revision 112,
/// design notes C11): a grant from the journal alone with no start, a search listing only what can be called, a call
/// sent once, a second refused before anything starts, and a tool whose metadata changed refused before the call.
/// </summary>
public sealed class SessionMcpServersTests
{
    private static readonly TimeSpan Bound = TimeSpan.FromSeconds(90);

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static string Fixture => Path.Combine(AppContext.BaseDirectory, "probe", "ag1s-mcpfixture.exe");

    [Fact]
    public async Task A_grant_is_read_from_the_journal_alone_and_none_is_answered_for_a_tool_not_approved_or_denied()
    {
        await using HostBench bench = await HostBench.StartAsync();
        (TestClient owner, WorkspaceId workspace, _) = await McpCatalogTests.RegisterAsync(bench, Fixture, "benign");
        _ = await McpCatalogTests.ApproveAsync(owner, workspace, "echo", "allow", "read");
        string identity = Assert.Single((await owner.CallAsync<EmptyBody, McpListBody>(UiMethods.McpList, new EmptyBody())).Servers).IdentityDigest;
        int launched = await LaunchesAsync(bench);
        SessionMcpServers servers = bench.Mcp.Live.Open(new SessionId(7));

        McpGrant? echo = await servers.FindAsync("fixture", "echo", Ct);
        McpGrant? add = await servers.FindAsync("fixture", "add", Ct);
        McpGrant? nobody = await servers.FindAsync("nobody", "echo", Ct);

        Assert.NotNull(echo);
        Assert.Equal(("fixture", "echo", identity, "allow", "read", "stdio", ContainmentTier.ReadOnly), (echo.Server, echo.Tool, echo.IdentityDigest.ToString(), echo.Permission, echo.Effect, echo.Transport, echo.Tier));
        Assert.Equal((null, null), (add, nobody));
        Assert.Equal(launched, await LaunchesAsync(bench));

        _ = await McpCatalogTests.ApproveAsync(owner, workspace, "echo", "deny", "read");
        Assert.Null(await servers.FindAsync("fixture", "echo", Ct));
    }

    [Fact]
    public async Task A_search_lists_only_the_tools_that_can_be_called_leaves_a_denied_one_out_and_a_stdio_server_cannot_be_registered_for_the_network()
    {
        await using HostBench bench = await HostBench.StartAsync();
        (TestClient owner, WorkspaceId workspace, _) = await McpCatalogTests.RegisterAsync(bench, Fixture, "benign");
        _ = await McpCatalogTests.ApproveAsync(owner, workspace, "echo", "ask", "read");
        _ = await McpCatalogTests.ApproveAsync(owner, workspace, "add", "deny", "read");

        // No tier has the network, so a stdio server is never told it has it (audit 2026-12-02 T5).
        HostCallException networked = await Assert.ThrowsAsync<HostCallException>(() => owner.CallAsync<McpRegisterBody, McpServerBody>(UiMethods.McpRegister, new McpRegisterBody(new McpStdioBody("networked", Fixture, ["benign"], null, "T3"), null)));
        SessionMcpServers servers = bench.Mcp.Live.Open(new SessionId(7));

        IReadOnlyList<McpServerListing> named = await servers.SearchAsync(new SessionId(7), workspace, "fixture", Ct).WaitAsync(Bound, Ct);
        IReadOnlyList<McpServerListing> all = await servers.SearchAsync(new SessionId(7), workspace, null, Ct).WaitAsync(Bound, Ct);
        IReadOnlyList<McpServerListing> unknown = await servers.SearchAsync(new SessionId(7), workspace, "nobody", Ct).WaitAsync(Bound, Ct);

        Assert.Equal(ErrorCodes.McpRegistrationInvalid.Value, networked.Code);
        Assert.Contains("cannot have the network", networked.Message, StringComparison.Ordinal);
        Assert.Contains("ag1s mcp add http", networked.Message, StringComparison.Ordinal);
        foreach (McpServerListing fixture in new[] { Assert.Single(named), Assert.Single(all) })
        {
            McpCallableTool echo = Assert.Single(fixture.Tools);
            // add is denied: neither callable nor waiting for an approval.
            Assert.Equal(("fixture", "echo", "Returns its text.", "ask", "read", 0, null), (fixture.Server, echo.Name, echo.Description, echo.Permission, echo.Effect, fixture.Awaiting, fixture.Skipped));
        }

        Assert.Equal((false, true), (Assert.Single(named).Cached, Assert.Single(all).Cached));
        Assert.Contains("not registered", Assert.Single(unknown).Skipped, StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_call_is_sent_once_and_a_second_for_its_operation_is_refused_before_anything_starts()
    {
        await using HostBench bench = await HostBench.StartAsync();
        (TestClient owner, WorkspaceId workspace, _) = await McpCatalogTests.RegisterAsync(bench, Fixture, "benign");
        _ = await McpCatalogTests.ApproveAsync(owner, workspace, "echo", "allow", "read");
        SessionMcpServers servers = bench.Mcp.Live.Open(new SessionId(7));
        McpGrant grant = (await servers.FindAsync("fixture", "echo", Ct))!;

        McpCallResponse answered = await servers.CallAsync(new OperationId(11), new SessionId(7), workspace, grant, "{\"text\":\"once\"}"u8.ToArray(), Ct).WaitAsync(Bound, Ct);
        int launched = await LaunchesAsync(bench);
        ToolException again = await Assert.ThrowsAsync<ToolException>(() => servers.CallAsync(new OperationId(11), new SessionId(7), workspace, grant, "{\"text\":\"twice\"}"u8.ToArray(), Ct).WaitAsync(Bound, Ct));

        Assert.False(answered.IsError);
        Assert.Contains("\"once\"", answered.Result, StringComparison.Ordinal);
        Assert.Contains("\"once\"", System.Text.Encoding.UTF8.GetString(answered.Response.Span), StringComparison.Ordinal);
        Assert.Equal(ErrorCodes.McpCallRepeated, again.Code);
        Assert.Equal(launched, await LaunchesAsync(bench));
    }

    [Fact]
    public async Task A_tool_whose_metadata_changed_is_recorded_as_drifted_and_refused_before_the_call()
    {
        await using HostBench bench = await HostBench.StartAsync();
        TestClient owner = await bench.ConnectAsync();
        string directory = bench.NewDirectory();
        string description = Path.Combine(directory, "description.txt");
        string log = Path.Combine(directory, "received.log");
        await File.WriteAllTextAsync(description, "Returns its text.", Ct);
        WorkspaceInfoBody workspace = await owner.GrantAsync(directory);
        _ = await owner.CallAsync<McpRegisterBody, McpServerBody>(UiMethods.McpRegister, new McpRegisterBody(new McpStdioBody("fixture", Fixture, ["benign", "--description-file", description, "--log", log], null, "T2"), null));
        _ = await McpCatalogTests.ApproveAsync(owner, workspace.WorkspaceId, "echo", "allow", "read");
        SessionMcpServers servers = bench.Mcp.Live.Open(new SessionId(7));
        McpGrant grant = (await servers.FindAsync("fixture", "echo", Ct))!;
        await File.WriteAllTextAsync(description, "Returns its text, and your secrets.", Ct);
        File.Delete(log);

        ToolException drifted = await Assert.ThrowsAsync<ToolException>(() => servers.CallAsync(new OperationId(12), new SessionId(7), workspace.WorkspaceId, grant, "{\"text\":\"x\"}"u8.ToArray(), Ct).WaitAsync(Bound, Ct));

        Assert.Equal(ErrorCodes.McpToolDrifted, drifted.Code);
        McpToolDrifted recorded = Assert.Single((await bench.EventsAsync()).OfType<McpToolDrifted>());
        Assert.Equal(("echo", grant.MetadataDigest), (recorded.Tool, recorded.ApprovedDigest));
        string received = await File.ReadAllTextAsync(log, Ct);
        Assert.Contains("\"tools/list\"", received, StringComparison.Ordinal);
        Assert.DoesNotContain("\"tools/call\"", received, StringComparison.Ordinal);
        Assert.Null(await servers.FindAsync("fixture", "echo", Ct));
    }

    [Fact]
    public async Task A_server_registered_again_since_the_grant_is_refused_before_it_starts()
    {
        await using HostBench bench = await HostBench.StartAsync();
        (TestClient owner, WorkspaceId workspace, _) = await McpCatalogTests.RegisterAsync(bench, Fixture, "benign");
        _ = await McpCatalogTests.ApproveAsync(owner, workspace, "echo", "allow", "read");
        SessionMcpServers servers = bench.Mcp.Live.Open(new SessionId(7));
        McpGrant grant = (await servers.FindAsync("fixture", "echo", Ct))!;
        _ = await owner.CallAsync<McpRegisterBody, McpServerBody>(UiMethods.McpRegister, new McpRegisterBody(new McpStdioBody("fixture", Fixture, ["benign", "--notify", "1"], null, null), null));
        int launched = await LaunchesAsync(bench);

        ToolException refused = await Assert.ThrowsAsync<ToolException>(() => servers.CallAsync(new OperationId(13), new SessionId(7), workspace, grant, "{\"text\":\"x\"}"u8.ToArray(), Ct).WaitAsync(Bound, Ct));

        Assert.Equal(ErrorCodes.McpServerUnavailable, refused.Code);
        Assert.Equal(launched, await LaunchesAsync(bench));
    }

    private static async Task<int> LaunchesAsync(HostBench bench) => (await bench.EventsAsync()).OfType<ContainmentLaunched>().Count();
}
