using Ag1.Contracts.Events;
using Ag1.Contracts.Ipc;
using Ag1.Domain.Errors;
using Ag1.Domain.Ids;
using Ag1.Domain.Mcp;
using Ag1.Host.Mcp;
using Ag1.Host.Tests.Support;
using Ag1.Mcp;
using Ag1.Testing;
using Ag1.Testing.Models;
using Microsoft.Extensions.Time.Testing;

namespace Ag1.Host.Tests.Mcp;

/// <summary>
/// The lifecycle of a session's live stdio server against the real Host, launcher and contained fixture (audit 2026-12-02 T3, T4,
/// T10): started once and reused; ended after its idle time on the test's own clock, when the owner removes it, when the policy
/// changes, when the workspace is revoked; restarted once after a failure and then left down; a hung call timed out and a flood of
/// notifications refused without harm to the Host.
/// </summary>
public sealed class McpLiveServerTests
{
    private static readonly TimeSpan Bound = TimeSpan.FromSeconds(90);

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static string Fixture => Path.Combine(AppContext.BaseDirectory, "probe", "ag1s-mcpfixture.exe");

    [Fact]
    public async Task A_server_left_unused_for_its_idle_time_on_the_injected_clock_is_ended_and_started_again_at_its_next_use()
    {
        await using HostBench bench = await HostBench.StartAsync();
        (TestClient owner, WorkspaceId workspace, _) = await McpCatalogTests.RegisterAsync(bench, Fixture, "benign");
        _ = await McpCatalogTests.ApproveAsync(owner, workspace, "echo", "allow", "read");
        var time = new FakeTimeProvider(TestClock.Start);
        bench.Mcp.Live.UseTime(time);
        SessionMcpServers servers = bench.Mcp.Live.Open(new SessionId(41));

        Assert.Equal("{\"content\":[{\"type\":\"text\",\"text\":\"a\"}],\"isError\":false}", (await CallAsync(servers, workspace, 1, "echo", "{\"text\":\"a\"}")).Result);
        McpLiveServer live = servers.Servers["fixture"];
        int pid = live.Pid!.Value;
        Task ended = live.Ended;

        time.Advance(TimeSpan.FromSeconds(599));
        Assert.False(ended.IsCompleted);
        time.Advance(TimeSpan.FromSeconds(1));
        await ended.WaitAsync(Bound, Ct);

        Assert.False(live.IsLive);
        Assert.Contains((await bench.EventsAsync()).OfType<ContainmentExited>(), exited => exited.Pid == pid);
        _ = await CallAsync(servers, workspace, 2, "echo", "{\"text\":\"b\"}");
        Assert.Equal((2, 0), (live.Starts, live.Failures));
    }

    [Fact]
    public async Task A_server_the_owner_removes_or_adds_again_is_ended_at_once_and_a_removed_one_is_not_started_again()
    {
        await using HostBench bench = await HostBench.StartAsync();
        (TestClient owner, WorkspaceId workspace, _) = await McpCatalogTests.RegisterAsync(bench, Fixture, "benign");
        _ = await McpCatalogTests.ApproveAsync(owner, workspace, "echo", "allow", "read");
        SessionMcpServers servers = bench.Mcp.Live.Open(new SessionId(42));
        _ = await CallAsync(servers, workspace, 1, "echo", "{\"text\":\"a\"}");
        McpLiveServer live = servers.Servers["fixture"];

        _ = await owner.CallAsync<McpRegisterBody, McpServerBody>(UiMethods.McpAdd, new McpRegisterBody(new McpStdioBody("fixture", Fixture, ["benign", "--notify", "1"]))).WaitAsync(Bound, Ct);
        await live.Ended.WaitAsync(Bound, Ct);
        _ = await McpCatalogTests.ApproveAsync(owner, workspace, "echo", "allow", "read");
        _ = await CallAsync(servers, workspace, 2, "echo", "{\"text\":\"b\"}");
        Assert.True(live.IsLive);

        McpListBody listed = await owner.CallAsync<McpRemoveBody, McpListBody>(UiMethods.McpRemove, new McpRemoveBody("fixture")).WaitAsync(Bound, Ct);
        await live.Ended.WaitAsync(Bound, Ct);

        Assert.False(Assert.Single(listed.Servers).Enabled);
        Assert.False(live.IsLive);
        Assert.Null(await servers.FindAsync("fixture", "echo", Ct));
        McpServerDrifted removed = Assert.Single((await bench.EventsAsync()).OfType<McpServerDrifted>());
        Assert.Equal(Control.McpRequests.RemovedDigest, removed.ActualSha256);
    }

    [Fact]
    public async Task A_change_of_policy_and_the_revocation_of_the_workspace_end_the_live_server()
    {
        await using HostBench bench = await HostBench.StartAsync();
        (TestClient owner, WorkspaceId workspace, _) = await McpCatalogTests.RegisterAsync(bench, Fixture, "benign");
        _ = await McpCatalogTests.ApproveAsync(owner, workspace, "echo", "allow", "read");
        SessionInfoBody session = await owner.CreateSessionAsync(workspace, HostBench.Script(McpLiveSessionTests.Call("c1", "echo", "{\"text\":\"a\"}"), ModelScript.Say("Done."), McpLiveSessionTests.Call("c2", "echo", "{\"text\":\"b\"}"), ModelScript.Say("Done.")));
        _ = await owner.PromptAsync(session.SessionId, "Echo.").WaitAsync(Bound, Ct);
        McpLiveServer live = bench.Mcp.Live.Sessions[session.SessionId].Servers["fixture"];

        _ = await owner.SetModeAsync("autonomous").WaitAsync(Bound, Ct);
        await live.Ended.WaitAsync(Bound, Ct);
        Assert.False(live.IsLive);

        _ = await owner.PromptAsync(session.SessionId, "Echo again.").WaitAsync(Bound, Ct);
        Assert.Equal((2, 0), (live.Starts, live.Failures));
        await owner.CallAsync<WorkspaceRefBody, EmptyBody>(UiMethods.WorkspaceRevoke, new WorkspaceRefBody(workspace)).WaitAsync(Bound, Ct);
        await live.Ended.WaitAsync(Bound, Ct);
        Assert.False(live.IsLive);
    }

    [Fact]
    public async Task A_server_that_fails_is_started_again_once_and_after_a_second_failure_stays_down_for_the_session()
    {
        await using HostBench bench = await HostBench.StartAsync();
        (TestClient owner, WorkspaceId workspace, _) = await McpCatalogTests.RegisterAsync(bench, Fixture, "benign", "--crashes");
        _ = await McpCatalogTests.ApproveAsync(owner, workspace, "crash", "allow", "write");
        _ = await McpCatalogTests.ApproveAsync(owner, workspace, "echo", "allow", "read");
        int before = await McpLiveSessionTests.LaunchesAsync(bench);
        SessionMcpServers servers = bench.Mcp.Live.Open(new SessionId(43));

        // A crash in the middle of a call is the server's failure after the request left: never a refusal (audit K1).
        McpException first = await Assert.ThrowsAsync<McpException>(() => CallAsync(servers, workspace, 1, "crash", "{}"));
        _ = await CallAsync(servers, workspace, 2, "echo", "{\"text\":\"again\"}");
        McpLiveServer live = servers.Servers["fixture"];
        Assert.Equal((2, 1, true), (live.Starts, live.Failures, live.IsLive));
        _ = await Assert.ThrowsAsync<McpException>(() => CallAsync(servers, workspace, 3, "crash", "{}"));
        ToolException down = await Assert.ThrowsAsync<ToolException>(() => CallAsync(servers, workspace, 4, "echo", "{\"text\":\"no\"}"));

        Assert.Equal(ErrorCodes.McpConnectionLost, first.Code);
        Assert.Equal(ErrorCodes.McpServerDown, down.Code);
        Assert.Contains("failed 2 times in this session", down.Message, StringComparison.Ordinal);
        Assert.Equal((2, 2, false), (live.Starts, live.Failures, live.IsLive));
        Assert.Equal(2, await McpLiveSessionTests.LaunchesAsync(bench) - before);
    }

    [Fact]
    public async Task A_hung_call_times_out_on_the_registrations_call_limit_on_the_injected_clock_and_the_Host_goes_on()
    {
        await using HostBench bench = await HostBench.StartAsync();
        TestClient owner = await bench.ConnectAsync();
        string directory = bench.NewDirectory();
        string log = Path.Combine(directory, "received.log");
        WorkspaceId workspace = (await owner.GrantAsync(directory)).WorkspaceId;
        _ = await owner.CallAsync<McpRegisterBody, McpServerBody>(UiMethods.McpAdd, new McpRegisterBody(new McpStdioBody("fixture", Fixture, ["benign", "--silent", "--log", log], null, "T2")));
        _ = await McpCatalogTests.ApproveAsync(owner, workspace, "echo", "allow", "read");
        var time = new FakeTimeProvider(TestClock.Start);
        bench.Mcp.Live.UseTime(time);
        SessionMcpServers servers = bench.Mcp.Live.Open(new SessionId(44));

        Task<McpCallResponse> call = CallAsync(servers, workspace, 1, "echo", "{\"text\":\"x\"}");
        await McpLog.ContainsAsync(log, "\"tools/call\"");
        time.Advance(TimeSpan.FromSeconds(59));
        Assert.False(call.IsCompleted);
        time.Advance(TimeSpan.FromSeconds(1));

        McpException timedOut = await Assert.ThrowsAsync<McpException>(() => call.WaitAsync(Bound, Ct));
        Assert.Equal(ErrorCodes.McpTimedOut, timedOut.Code);
        McpLiveServer live = servers.Servers["fixture"];
        await live.Ended.WaitAsync(Bound, Ct);
        Assert.Equal((false, 1), (live.IsLive, live.Failures));
        Assert.Equal(bench.Options.BuildId, (await owner.StatusAsync().WaitAsync(Bound, Ct)).BuildId);
    }

    [Fact]
    public async Task Notifications_and_progress_have_their_own_bound_and_a_flood_past_it_fails_the_server_without_harm_to_the_Host()
    {
        await using HostBench bench = await HostBench.StartAsync();
        (TestClient owner, WorkspaceId workspace, _) = await McpCatalogTests.RegisterAsync(bench, Fixture, "benign", "--notify", "500", "--progress", "300");
        _ = await McpCatalogTests.ApproveAsync(owner, workspace, "echo", "allow", "read");
        SessionMcpServers servers = bench.Mcp.Live.Open(new SessionId(45));

        // 500 log notifications and 300 progress notifications before the answer: far past the 128 messages of an operation.
        Assert.False((await CallAsync(servers, workspace, 1, "echo", "{\"text\":\"chatty\"}")).IsError);

        // A server that floods more than 10,000 notifications into one operation is refused; no tool of it can be approved, since
        // it cannot even be listed, so the grant here is made by hand, as the journal would hold it.
        McpServerBody flood = await owner.CallAsync<McpRegisterBody, McpServerBody>(UiMethods.McpAdd, new McpRegisterBody(new McpStdioBody("flood", Fixture, ["benign", "--notify", "10001"]))).WaitAsync(Bound, Ct);
        Domain.Primitives.Sha256Digest identity = Domain.Primitives.Sha256Digest.Parse(flood.IdentityDigest);
        McpGrant flooded = new("flood", "echo", identity, identity, "allow", "read", "stdio", Domain.Containment.ContainmentTier.ReadOnly);
        ToolException refused = await Assert.ThrowsAsync<ToolException>(() => servers.CallAsync(new OperationId(2), new SessionId(45), workspace, flooded, "{\"text\":\"x\"}"u8.ToArray(), Ct).WaitAsync(Bound, Ct));

        Assert.Equal(ErrorCodes.McpOperationTooLarge, refused.Code);
        Assert.Equal((false, 1), (servers.Servers["flood"].IsLive, servers.Servers["flood"].Failures));
        Assert.True(servers.Servers["fixture"].IsLive);
        Assert.Equal(bench.Options.BuildId, (await owner.StatusAsync().WaitAsync(Bound, Ct)).BuildId);
    }

    [Theory]
    [InlineData("2025-06-18")]
    [InlineData("2025-03-26")]
    [InlineData("2024-11-05")]
    public async Task A_server_of_an_older_accepted_revision_is_used_and_its_revision_kept(string revision)
    {
        await using HostBench bench = await HostBench.StartAsync();
        (TestClient owner, WorkspaceId workspace, _) = await McpCatalogTests.RegisterAsync(bench, Fixture, "benign", "--revision", revision);
        _ = await McpCatalogTests.ApproveAsync(owner, workspace, "echo", "allow", "read");
        SessionMcpServers servers = bench.Mcp.Live.Open(new SessionId(46));

        Assert.False((await CallAsync(servers, workspace, 1, "echo", "{\"text\":\"old\"}")).IsError);
        Assert.Equal(revision, servers.Servers["fixture"].Revision);
    }

    [Fact]
    public async Task A_server_that_offers_a_revision_not_accepted_is_refused_naming_it_before_any_call()
    {
        await using HostBench bench = await HostBench.StartAsync();
        TestClient owner = await bench.ConnectAsync();
        WorkspaceInfoBody workspace = await owner.GrantAsync(bench.NewDirectory());
        _ = await owner.CallAsync<McpRegisterBody, McpServerBody>(UiMethods.McpAdd, new McpRegisterBody(new McpStdioBody("fixture", Fixture, ["benign", "--revision", "2026-07-28"])));

        McpTestResultBody tested = await owner.CallAsync<McpTestBody, McpTestResultBody>(UiMethods.McpTest, new McpTestBody("fixture", workspace.WorkspaceId)).WaitAsync(Bound, Ct);

        Assert.False(tested.Ok);
        Assert.Equal(("start and handshake", ErrorCodes.McpRevisionMismatch.Value), (tested.FailedAt, tested.ErrorCode));
        Assert.Contains("offered revision 2026-07-28", tested.Summary, StringComparison.Ordinal);
    }

    private static async Task<McpCallResponse> CallAsync(SessionMcpServers servers, WorkspaceId workspace, int operation, string tool, string arguments)
    {
        McpGrant grant = await servers.FindAsync("fixture", tool, Ct) ?? throw new InvalidOperationException("no grant for " + tool);
        return await servers.CallAsync(new OperationId((UInt128)operation), servers.SessionId, workspace, grant, System.Text.Encoding.UTF8.GetBytes(arguments), Ct).WaitAsync(Bound, Ct);
    }
}
