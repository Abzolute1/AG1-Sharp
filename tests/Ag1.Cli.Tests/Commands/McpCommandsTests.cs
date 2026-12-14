using Ag1.Cli.Tests.Support;
using Ag1.Host.Tests.Support;

namespace Ag1.Cli.Tests.Commands;

/// <summary>
/// <c>ag1s mcp register stdio|http</c> and <c>ag1s mcp list</c> (plan revision 110, design notes C9): a registration
/// asked on the approval screen and recorded, the variables and headers by reference, the list, and a malformed option refused
/// before the Host is asked anything.
/// </summary>
public sealed class McpCommandsTests
{
    // A registration hashes its executable and never starts it, so any program beside the tests serves (the probe is one).
    private static string Fixture => Path.Combine(AppContext.BaseDirectory, "probe", "ag1s-probe.exe");

    [Fact]
    public async Task A_stdio_server_is_registered_after_the_question_and_listed()
    {
        await using HostBench bench = await HostBench.StartAsync();

        (int registered, ScriptedTerminal register) = await AgAsync(bench, "mcp", "register", "stdio", "fixture", Fixture, "--var", "FIXTURE_TOKEN=mcp.fixture", "--tier", "T2", "--", "benign", "--log", "x");
        (int listed, ScriptedTerminal list) = await AgAsync(bench, "mcp", "list");

        Assert.Equal((ExitCodes.Success, ExitCodes.Success), (registered, listed));
        Assert.Contains("approved: mcp.register", register.MainScreen, StringComparison.Ordinal);
        Assert.Contains("\nregistered  fixture  stdio  sha256:", register.MainScreen, StringComparison.Ordinal);
        Assert.Contains("in tier T2", register.Output, StringComparison.Ordinal);
        Assert.Contains("from the vault: mcp.fixture", register.Output, StringComparison.Ordinal);
        Assert.Contains("--log", register.Output, StringComparison.Ordinal);
        Assert.StartsWith("fixture  stdio  enabled  sha256:", list.Output, StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_relative_executable_is_registered_by_its_full_path()
    {
        string relative = Path.GetRelativePath(Environment.CurrentDirectory, Fixture);
        Assert.False(Path.IsPathFullyQualified(relative));
        await using HostBench first = await HostBench.StartAsync();
        await using HostBench second = await HostBench.StartAsync();

        (int byRelative, ScriptedTerminal relativeTerminal) = await AgAsync(first, "mcp", "register", "stdio", "fixture", relative);
        (int byFull, ScriptedTerminal fullTerminal) = await AgAsync(second, "mcp", "register", "stdio", "fixture", Fixture);

        // The identity digest covers the executable's path, so the same digest is the same full path.
        Assert.Equal((ExitCodes.Success, ExitCodes.Success), (byRelative, byFull));
        Assert.Equal(Registered(fullTerminal), Registered(relativeTerminal));
    }

    private static string Registered(ScriptedTerminal terminal) =>
        Assert.Single(terminal.MainScreen.Split('\n'), static line => line.StartsWith("registered  ", StringComparison.Ordinal));

    [Fact]
    public async Task An_http_server_is_registered_with_its_headers_by_reference()
    {
        await using HostBench bench = await HostBench.StartAsync();

        (int registered, ScriptedTerminal register) = await AgAsync(bench, "mcp", "register", "http", "remote", "https://mcp.example.com/rpc", "--header", "Authorization=mcp.remote:Bearer ");

        Assert.Equal(ExitCodes.Success, registered);
        Assert.Contains("\nregistered  remote  http  sha256:", register.MainScreen, StringComparison.Ordinal);
        Assert.Contains("from the vault: mcp.remote, after \"Bearer \"", register.Output, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("stdio", "--var", "NOEQUALS")]
    [InlineData("stdio", "--var", "=reference")]
    [InlineData("stdio", "--var", "NAME=")]
    [InlineData("http", "--header", "NoEquals")]
    public async Task A_malformed_variable_or_header_is_a_usage_error_and_asks_nothing(string transport, string option, string value)
    {
        await using HostBench bench = await HostBench.StartAsync();
        string target = string.Equals(transport, "stdio", StringComparison.Ordinal) ? Fixture : "https://mcp.example.com/rpc";

        (int exit, ScriptedTerminal terminal) = await AgAsync(bench, "mcp", "register", transport, "fixture", target, option, value);

        Assert.Equal(ExitCodes.Usage, exit);
        Assert.DoesNotContain("approved:", terminal.MainScreen, StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_list_with_no_server_says_how_to_register_one()
    {
        await using HostBench bench = await HostBench.StartAsync();

        (int exit, ScriptedTerminal terminal) = await AgAsync(bench, "mcp", "list");

        Assert.Equal((ExitCodes.Success, string.Empty), (exit, terminal.Output));
        Assert.Contains("no MCP server is registered", Assert.Single(terminal.Errors), StringComparison.Ordinal);
    }

    private static async Task<(int Exit, ScriptedTerminal Terminal)> AgAsync(HostBench bench, params string[] args)
    {
        ScriptedTerminal terminal = ScriptedTerminal.ApprovingHostControl();
        return (await RunTests.AgAsync(bench, terminal, offline: true, args), terminal);
    }
}
