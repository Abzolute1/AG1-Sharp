using Ag1.Cli.Tests.Support;
using Ag1.Host.Tests.Support;

namespace Ag1.Cli.Tests.Commands;

/// <summary>
/// <c>ag1s mcp add|test|remove</c> (audit 2026-12-02, item 7): an addition asked on the approval screen that shows what will run and
/// in which tier, its lifecycle given as options; a test that starts the contained fixture and says in words how it went; a removal
/// that disables the server; and a stdio server for the network tier, or a malformed tool timeout, refused before anything is asked.
/// </summary>
public sealed class McpSetupCommandsTests
{
    private static string Fixture => Path.Combine(AppContext.BaseDirectory, "probe", "ag1s-mcpfixture.exe");

    [Fact]
    public async Task A_server_is_added_with_its_lifecycle_tested_in_words_and_removed()
    {
        await using HostBench bench = await HostBench.StartAsync();
        string workspace = bench.NewDirectory();
        Assert.Equal(ExitCodes.Success, (await AgAsync(bench, "workspace", "grant", workspace)).Exit);

        (int added, ScriptedTerminal add) = await AgAsync(bench, "mcp", "add", "stdio", "fixture", Fixture, "--idle", "120", "--call-timeout", "30", "--call-max", "900", "--tool-timeout", "echo=600", "--", "benign");
        (int tested, ScriptedTerminal test) = await AgAsync(bench, "mcp", "test", "fixture", "--workspace", workspace);
        (int removed, ScriptedTerminal remove) = await AgAsync(bench, "mcp", "remove", "fixture");
        (int listed, ScriptedTerminal list) = await AgAsync(bench, "mcp", "list");

        Assert.Equal((ExitCodes.Success, ExitCodes.Success, ExitCodes.Success, ExitCodes.Success), (added, tested, removed, listed));
        Assert.Contains("approved: mcp.register", add.MainScreen, StringComparison.Ordinal);
        Assert.Contains("Runs", add.Output, StringComparison.Ordinal);
        Assert.Contains(Fixture + " benign, contained in T1 (reads the workspace, writes nothing of it, no network)", add.Output, StringComparison.Ordinal);
        Assert.Contains("ended after 120 s unused; a call may go 30 s without word and take 900 s at most; echo 600 s; running in 0 sessions", add.Output, StringComparison.Ordinal);
        Assert.Contains("ok  fixture\nIt runs ", test.Output, StringComparison.Ordinal);
        Assert.Contains("speaking revision 2025-11-25, and listed 2 tools", test.Output, StringComparison.Ordinal);
        Assert.Contains("It calls itself ag1s-mcpfixture 1.", test.Output, StringComparison.Ordinal);
        Assert.Contains("echo  unapproved", test.Output, StringComparison.Ordinal);
        Assert.StartsWith("removed  fixture\n", remove.Output, StringComparison.Ordinal);
        Assert.StartsWith("fixture  stdio  disabled  sha256:", list.Output, StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_test_that_fails_says_where_and_why_and_exits_with_a_failure()
    {
        await using HostBench bench = await HostBench.StartAsync();
        string workspace = bench.NewDirectory();
        _ = await AgAsync(bench, "workspace", "grant", workspace);
        _ = await AgAsync(bench, "mcp", "add", "stdio", "fixture", Fixture, "--", "benign", "--revision", "2026-07-28");

        (int exit, ScriptedTerminal test) = await AgAsync(bench, "mcp", "test", "fixture", "--workspace", workspace);

        Assert.Equal(ExitCodes.Failure, exit);
        Assert.Contains("failed  fixture\n", test.Output, StringComparison.Ordinal);
        Assert.Contains("It failed at start and handshake: The MCP server offered revision 2026-07-28", test.Output, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("--tier", "T3")]
    [InlineData("--idle", "5")]
    public async Task A_stdio_server_for_the_network_tier_or_a_lifecycle_out_of_bounds_is_refused_and_asks_nothing(string option, string value)
    {
        await using HostBench bench = await HostBench.StartAsync();

        (int exit, ScriptedTerminal terminal) = await AgAsync(bench, "mcp", "add", "stdio", "fixture", Fixture, option, value);

        Assert.NotEqual(ExitCodes.Success, exit);
        Assert.DoesNotContain("approved:", terminal.MainScreen, StringComparison.Ordinal);
        Assert.Contains(string.Equals(option, "--tier", StringComparison.Ordinal) ? "cannot have the network" : "30 seconds to 24 hours", string.Join('\n', terminal.Errors), StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_malformed_tool_timeout_is_a_usage_error_and_asks_nothing()
    {
        await using HostBench bench = await HostBench.StartAsync();

        (int exit, ScriptedTerminal terminal) = await AgAsync(bench, "mcp", "add", "stdio", "fixture", Fixture, "--tool-timeout", "echo");

        Assert.Equal(ExitCodes.Usage, exit);
        Assert.DoesNotContain("approved:", terminal.MainScreen, StringComparison.Ordinal);
    }

    private static async Task<(int Exit, ScriptedTerminal Terminal)> AgAsync(HostBench bench, params string[] args)
    {
        ScriptedTerminal terminal = ScriptedTerminal.ApprovingHostControl();
        return (await RunTests.AgAsync(bench, terminal, offline: true, args), terminal);
    }
}
