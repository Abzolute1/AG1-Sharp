using Ag1.Cli.Tests.Support;
using Ag1.Host.Tests.Support;

namespace Ag1.Cli.Tests.Commands;

/// <summary>
/// <c>ag1s mcp tools</c>, <c>ag1s mcp approve</c> and the tools of <c>ag1s mcp list</c> (plan revision 111, design notes
/// C10): a catalog read from the contained fixture, a tool approved on the approval screen, the server's words sanitized and cut to
/// one line, and a workspace that is not granted refused before the server is reached.
/// </summary>
public sealed class McpToolCommandsTests
{
    private static string Fixture => Path.Combine(AppContext.BaseDirectory, "probe", "ag1s-mcpfixture.exe");

    [Fact]
    public async Task A_catalog_is_listed_a_tool_approved_on_the_approval_screen_and_listed_under_its_server()
    {
        await using HostBench bench = await HostBench.StartAsync();
        string workspace = await GrantAsync(bench);
        _ = await AgAsync(bench, "mcp", "register", "stdio", "fixture", Fixture, "--", "benign");

        (int listed, ScriptedTerminal tools) = await AgAsync(bench, "mcp", "tools", "fixture", "--workspace", workspace);
        (int approved, ScriptedTerminal approve) = await AgAsync(bench, "mcp", "approve", "fixture", "echo", "--permission", "allow", "--effect", "read", "--workspace", workspace);
        (int shown, ScriptedTerminal list) = await AgAsync(bench, "mcp", "list");

        Assert.Equal((ExitCodes.Success, ExitCodes.Success, ExitCodes.Success), (listed, approved, shown));
        Assert.Equal("echo  unapproved  Returns its text.\nadd  unapproved  Adds a and b.\n", tools.Output);
        Assert.Contains("approved: mcp.tool", approve.MainScreen, StringComparison.Ordinal);
        Assert.Contains("\napproved  fixture  echo\necho  approved  allow  read  Returns its text.\nadd  unapproved  Adds a and b.\n", approve.MainScreen, StringComparison.Ordinal);
        Assert.Contains("\n  echo  approved  allow  read\n", list.Output, StringComparison.Ordinal);
    }

    [Fact]
    public async Task The_servers_words_pass_the_sanitizer_and_only_their_first_line_is_shown()
    {
        await using HostBench bench = await HostBench.StartAsync();
        string workspace = await GrantAsync(bench);
        _ = await AgAsync(bench, "mcp", "register", "stdio", "fixture", Fixture, "--", "benign", "--description", "\u001b[31mred\u001b[0m first‮ line\nsecond line");

        (int exit, ScriptedTerminal tools) = await AgAsync(bench, "mcp", "tools", "fixture", "--workspace", workspace);

        Assert.Equal(ExitCodes.Success, exit);
        Assert.StartsWith("echo  unapproved  red first line\n", tools.Output, StringComparison.Ordinal);
        Assert.DoesNotContain("second line", tools.Output, StringComparison.Ordinal);
        Assert.DoesNotContain("\u001b", tools.Output, StringComparison.Ordinal);
        Assert.DoesNotContain("‮", tools.Output, StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_long_description_is_cut_to_100_characters()
    {
        await using HostBench bench = await HostBench.StartAsync();
        string workspace = await GrantAsync(bench);
        _ = await AgAsync(bench, "mcp", "register", "stdio", "fixture", Fixture, "--", "benign", "--description", new string('a', 150));

        (_, ScriptedTerminal tools) = await AgAsync(bench, "mcp", "tools", "fixture", "--workspace", workspace);

        Assert.StartsWith($"echo  unapproved  {new string('a', 99)}…\n", tools.Output, StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_workspace_that_is_not_granted_is_refused_before_the_server_is_reached()
    {
        await using HostBench bench = await HostBench.StartAsync();
        _ = await AgAsync(bench, "mcp", "register", "stdio", "fixture", Fixture, "--", "benign");

        (int exit, ScriptedTerminal tools) = await AgAsync(bench, "mcp", "tools", "fixture", "--workspace", bench.NewDirectory("elsewhere"));

        Assert.Equal((ExitCodes.Failure, string.Empty), (exit, tools.Output));
        Assert.Contains("is not a granted workspace", Assert.Single(tools.Errors), StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_trust_word_the_host_refuses_is_a_failure_with_its_code()
    {
        await using HostBench bench = await HostBench.StartAsync();
        string workspace = await GrantAsync(bench);
        _ = await AgAsync(bench, "mcp", "register", "stdio", "fixture", Fixture, "--", "benign");

        (int exit, ScriptedTerminal approve) = await AgAsync(bench, "mcp", "approve", "fixture", "echo", "--effect", "harmless", "--workspace", workspace);

        Assert.Equal(ExitCodes.Failure, exit);
        Assert.Contains("AG1-MCP-019", Assert.Single(approve.Errors), StringComparison.Ordinal);
        Assert.DoesNotContain("approved:", approve.MainScreen, StringComparison.Ordinal);
    }

    private static async Task<string> GrantAsync(HostBench bench)
    {
        string workspace = bench.NewDirectory();
        (int granted, _) = await AgAsync(bench, "workspace", "grant", workspace);
        Assert.Equal(ExitCodes.Success, granted);
        return workspace;
    }

    private static async Task<(int Exit, ScriptedTerminal Terminal)> AgAsync(HostBench bench, params string[] args)
    {
        ScriptedTerminal terminal = ScriptedTerminal.ApprovingHostControl();
        return (await RunTests.AgAsync(bench, terminal, offline: true, args), terminal);
    }
}
