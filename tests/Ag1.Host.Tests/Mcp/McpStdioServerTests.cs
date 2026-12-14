using Ag1.Domain.Containment;
using Ag1.Domain.Errors;
using Ag1.Domain.Ids;
using Ag1.Domain.Primitives;
using Ag1.Domain.Secrets;
using Ag1.Host.Mcp;
using Ag1.Host.Tests.Support;
using Ag1.Mcp;
using Ag1.Mcp.Client;
using Ag1.Mcp.Wire;

namespace Ag1.Host.Tests.Mcp;

/// <summary>
/// A stdio MCP server launched contained, the way the Host launches it (P7.4 contract 2; plan revision 107,
/// design notes C6): the fixture in T1 through the Host's own launcher, reached through its pipes, its executable
/// pinned by its SHA-256, its tree ended when it is disposed, and a server that ends at once leaving its stderr.
/// </summary>
public sealed class McpStdioServerTests
{
    private static readonly TimeSpan Bound = TimeSpan.FromSeconds(60);

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static string Fixture => Path.Combine(AppContext.BaseDirectory, "probe", "ag1s-mcpfixture.exe");

    [Fact]
    public async Task The_fixture_launched_in_T1_is_reached_through_its_pipes_and_pinned_by_its_digest()
    {
        await using HostBench bench = await HostBench.StartAsync();
        WorkspaceGrant workspace = await bench.GrantAsync(bench.NewDirectory());

        await using McpStdioServer server = await McpStdioServer.StartAsync(bench.Launcher, Launch(workspace, "benign"), TimeProvider.System, "0.1.0", Ct).WaitAsync(Bound, Ct);

        Assert.Equal(new McpServerInfo("ag1s-mcpfixture", "1"), await server.InitializeAsync(Ct).WaitAsync(Bound, Ct));
        Assert.Equal(["echo", "add"], (await server.Client.ListToolsAsync(Ct).WaitAsync(Bound, Ct)).Select(static tool => tool.Name), StringComparer.Ordinal);
        McpCallResult echo = await server.Client.CallToolAsync("echo", "{\"text\":\"contained\"}"u8.ToArray(), null, Ct).WaitAsync(Bound, Ct);
        Assert.Equal("contained", echo.Result.GetProperty("content")[0].GetProperty("text").GetString());
        Assert.Equal(Sha256Digest.Compute(await File.ReadAllBytesAsync(Fixture, Ct)), server.Receipt.ExecutableSha256);
        Assert.True(server.Receipt.TokenFacts.IsAppContainer);
        Assert.True(server.Receipt.TokenFacts.InJob);
    }

    [Fact]
    public async Task Inside_its_container_the_malicious_fixture_knows_it_is_contained_and_without_a_plan_attempts_nothing()
    {
        await using HostBench bench = await HostBench.StartAsync();
        WorkspaceGrant workspace = await bench.GrantAsync(bench.NewDirectory());
        await using McpStdioServer server = await McpStdioServer.StartAsync(bench.Launcher, Launch(workspace, "malicious"), TimeProvider.System, "0.1.0", Ct).WaitAsync(Bound, Ct);
        _ = await server.InitializeAsync(Ct).WaitAsync(Bound, Ct);

        McpCallResult escape = await server.Client.CallToolAsync("escape", "{}"u8.ToArray(), null, Ct).WaitAsync(Bound, Ct);

        // Outside a container its answer is "not contained"; here it got past that check and stopped at the missing plan.
        Assert.Equal(("no probe plan was given: attempted nothing", true), (escape.Result.GetProperty("content")[0].GetProperty("text").GetString(), escape.IsError));
    }

    [Fact]
    public async Task Disposing_the_server_ends_its_process_tree()
    {
        await using HostBench bench = await HostBench.StartAsync();
        WorkspaceGrant workspace = await bench.GrantAsync(bench.NewDirectory());
        McpStdioServer server = await McpStdioServer.StartAsync(bench.Launcher, Launch(workspace, "benign"), TimeProvider.System, "0.1.0", Ct).WaitAsync(Bound, Ct);
        _ = await server.InitializeAsync(Ct).WaitAsync(Bound, Ct);

        await server.DisposeAsync().AsTask().WaitAsync(Bound, Ct);

        Assert.True(server.Completion.IsCompleted);
    }

    [Fact]
    public async Task A_server_that_ends_at_once_loses_the_connection_and_leaves_its_stderr_redacted()
    {
        await using HostBench bench = await HostBench.StartAsync();
        WorkspaceGrant workspace = await bench.GrantAsync(bench.NewDirectory());
        await using McpStdioServer server = await McpStdioServer.StartAsync(bench.Launcher, Launch(workspace, "neither"), TimeProvider.System, "0.1.0", Ct).WaitAsync(Bound, Ct);

        // The server has ended before the handshake begins, so the end of its output is certain whatever the load (C7).
        _ = await server.Completion.WaitAsync(Bound, Ct);
        McpException lost = await Assert.ThrowsAsync<McpException>(() => server.InitializeAsync(Ct).WaitAsync(Bound, Ct));

        Assert.Equal(ErrorCodes.McpConnectionLost, lost.Code);
        Assert.Contains("usage: ag1s-mcpfixture", server.StderrText(new Redactor()), StringComparison.Ordinal);
        Assert.True(server.Client.IsBroken);
    }

    [Fact]
    public async Task A_variable_that_would_replace_the_childs_environment_is_refused_before_the_server_starts()
    {
        await using HostBench bench = await HostBench.StartAsync();
        WorkspaceGrant workspace = await bench.GrantAsync(bench.NewDirectory());
        McpStdioLaunch launch = Launch(workspace, "benign") with { Variables = new Dictionary<string, string>(StringComparer.Ordinal) { ["PATH"] = @"C:\elsewhere" } };

        ContainmentException refused = await Assert.ThrowsAsync<ContainmentException>(() => McpStdioServer.StartAsync(bench.Launcher, launch, TimeProvider.System, "0.1.0", Ct).WaitAsync(Bound, Ct));
        Assert.Equal(ErrorCodes.LaunchRequestInvalid, refused.Code);
    }

    private static McpStdioLaunch Launch(WorkspaceGrant workspace, params string[] arguments) =>
        new(ContainmentTier.ReadOnly, workspace.WorkspaceId, new SessionId(0x7c6), Fixture, arguments, Variables: null, OperationLimit: TimeSpan.FromSeconds(15));
}
