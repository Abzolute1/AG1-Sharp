using Ag1.Cli.Tests.Support;
using Ag1.Host;
using Ag1.Host.Egress;
using Ag1.Host.Tests.Egress.Support;
using Ag1.Host.Tests.Support;

namespace Ag1.Cli.Tests.Commands;

/// <summary>
/// <c>ag1s mcp search|show|add &lt;id&gt;</c> and <c>ag1s github status|access</c> in plain words against a real Host (the owner's
/// requests of 2026-12-03): the catalog shipped with the build searched and reviewed, each way to connect with what it needs and how it
/// may run; GitHub not connected with how to connect; the access table changed one rule at a time.
/// </summary>
public sealed class CatalogAndGitHubCommandsTests
{
    [Fact]
    public async Task The_catalog_is_searched_and_an_entry_reviewed_with_each_way_its_needs_and_its_risks()
    {
        await using HostBench bench = await StartAsync();

        (int searched, ScriptedTerminal search) = await AgAsync(bench, "mcp", "search", "docs");
        (int shown, ScriptedTerminal show) = await AgAsync(bench, "mcp", "show", "io.github.upstash/context7");
        (int unknown, ScriptedTerminal missing) = await AgAsync(bench, "mcp", "show", "io.github.nobody/nothing");
        (int bare, ScriptedTerminal nothing) = await AgAsync(bench, "mcp", "add");

        Assert.Equal((ExitCodes.Success, ExitCodes.Success, ExitCodes.Failure, ExitCodes.Usage), (searched, shown, unknown, bare));
        Assert.Contains("  io.github.upstash/context7  Context7 4.9.3  (remote, local)\n    Up-to-date docs for AI agents\n", search.Output, StringComparison.Ordinal);
        Assert.Contains("From the catalog shipped with AG1 Sharp, read 2026-12-03.", search.Output, StringComparison.Ordinal);
        Assert.Contains("Context7  4.9.3  by upstash", show.Output, StringComparison.Ordinal);
        Assert.Contains("remote-1  Remote server", show.Output, StringComparison.Ordinal);
        Assert.Contains("  Authorization (secret, typed when you add it)", show.Output, StringComparison.Ordinal);
        Assert.Contains("local-1  npm package @upstash/context7-mcp 4.9.3", show.Output, StringComparison.Ordinal);
        Assert.Contains("  --access internet: In a sandbox, with internet.", show.Output, StringComparison.Ordinal);
        Assert.Contains("(not available: Not available yet: a program in AG1 Sharp's sandbox cannot reach the internet", show.Output, StringComparison.Ordinal);
        Assert.Contains("local-2  mcpb package", show.Output, StringComparison.Ordinal);
        Assert.Contains("Add it with: ag1s mcp add io.github.upstash/context7 --option <id>", show.Output, StringComparison.Ordinal);
        Assert.Contains("The catalog has no server 'io.github.nobody/nothing'", Assert.Single(missing.Errors), StringComparison.Ordinal);
        Assert.Contains("name a catalog server ('ag1s mcp search' lists them)", Assert.Single(nothing.Errors), StringComparison.Ordinal);
    }

    [Fact]
    public async Task Github_says_it_is_not_connected_and_how_to_connect_and_its_access_table_is_changed_one_rule_at_a_time()
    {
        await using HostBench bench = await StartAsync();

        (int status, ScriptedTerminal state) = await AgAsync(bench, "github", "status");
        (int blocked, ScriptedTerminal blocking) = await AgAsync(bench, "github", "access", "set", "octo/secret", "none");
        (int readOnly, _) = await AgAsync(bench, "github", "access", "set", "*", "read", "--model", "local");
        (int defaulted, _) = await AgAsync(bench, "github", "access", "default", "read");
        (int removed, ScriptedTerminal after) = await AgAsync(bench, "github", "access", "remove", "octo/secret");
        (int bad, ScriptedTerminal refusing) = await AgAsync(bench, "github", "access", "set", "octo", "read");
        (int repos, ScriptedTerminal listing) = await AgAsync(bench, "github", "repos");

        Assert.Equal((ExitCodes.Success, ExitCodes.Success, ExitCodes.Success, ExitCodes.Success, ExitCodes.Success, ExitCodes.Failure, ExitCodes.Failure), (status, blocked, readOnly, defaulted, removed, bad, repos));
        Assert.StartsWith("Not connected\n", state.Output, StringComparison.Ordinal);
        Assert.Contains("Sign in with the GitHub CLI: not available. The GitHub CLI is not installed. Get it from https://cli.github.com, or run: winget install GitHub.cli", state.Output, StringComparison.Ordinal);
        Assert.Contains("Paste a token: Create a fine-grained token", state.Output, StringComparison.Ordinal);
        Assert.Contains("Every repository, every model: read and write\n  octo/secret, every model: no access\n", blocking.Output, StringComparison.Ordinal);
        Assert.StartsWith("Every repository, every model: read only\n  every repository, local models: read only\n", after.Output, StringComparison.Ordinal);
        Assert.Contains("The rule that names a request most exactly decides it", after.Output, StringComparison.Ordinal);
        Assert.Contains("'octo' is not a repository", Assert.Single(refusing.Errors), StringComparison.Ordinal);
        Assert.Contains("GitHub is not connected. Connect it first", Assert.Single(listing.Errors), StringComparison.Ordinal);
    }

    private static Task<HostBench> StartAsync() =>
        HostBench.StartAsync(providers: new ProviderComposition(null, new ScriptedResolver(), new ProviderConnector(), new EmptyVault(), [], Connect: new ConnectComposition(Find: static _ => null)));

    private static async Task<(int Exit, ScriptedTerminal Terminal)> AgAsync(HostBench bench, params string[] args)
    {
        var terminal = new ScriptedTerminal { IsInteractive = true };
        return (await RunTests.AgAsync(bench, terminal, offline: true, args), terminal);
    }
}
