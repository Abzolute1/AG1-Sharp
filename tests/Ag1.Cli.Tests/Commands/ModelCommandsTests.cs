using Ag1.Cli.Commands;
using Ag1.Cli.Tests.Support;
using Ag1.Contracts.Ipc;
using Ag1.Host.Tests.Support;

namespace Ag1.Cli.Tests.Commands;

/// <summary>
/// <c>ag1s model list|use|add|remove</c> (audit 2026-12-02, P1): the models the Host knows with the one in use marked; the owner's
/// own model, its place read from its URL; the default of new sessions chosen without a restart; an effort only for a session.
/// </summary>
public sealed class ModelCommandsTests
{
    [Fact]
    public async Task The_owner_adds_a_model_of_their_own_chooses_it_for_new_sessions_and_removes_it()
    {
        await using HostBench bench = await HostBench.StartAsync();

        (int listed, ScriptedTerminal before) = await AgAsync(bench, "model", "list");
        (int added, ScriptedTerminal adding) = await AgAsync(bench, "model", "add", "ollama-qwen", "--url", "http://127.0.0.1:11434", "--model", "qwen3:8b", "--window", "40960");
        (int used, ScriptedTerminal using_) = await AgAsync(bench, "model", "use", "ollama-qwen");
        (int removed, ScriptedTerminal removing) = await AgAsync(bench, "model", "remove", "ollama-qwen");

        Assert.Equal((ExitCodes.Success, ExitCodes.Success, ExitCodes.Success, ExitCodes.Success), (listed, added, used, removed));
        Assert.Contains("  anthropic ", before.Output, StringComparison.Ordinal);
        Assert.Contains("new sessions: no model chosen; choose one with  ag1s model use <id>", before.Output, StringComparison.Ordinal);
        Assert.Contains("  ollama-qwen ", adding.Output, StringComparison.Ordinal);
        Assert.Contains("this machine  (yours)", adding.Output, StringComparison.Ordinal);
        Assert.Contains("* ollama-qwen ", using_.Output, StringComparison.Ordinal);
        Assert.Contains("new sessions: ollama-qwen, effort high", using_.Output, StringComparison.Ordinal);
        Assert.DoesNotContain("ollama-qwen", removing.Output, StringComparison.Ordinal);
    }

    [Fact]
    public async Task An_effort_without_a_session_or_a_session_that_is_not_an_id_is_a_usage_error_before_the_Host_is_asked()
    {
        await using HostBench bench = await HostBench.StartAsync();

        (int effort, ScriptedTerminal noSession) = await AgAsync(bench, "model", "use", "anthropic", "--effort", "max");
        (int session, _) = await AgAsync(bench, "model", "use", "anthropic", "--session", "not-a-session");
        (int word, _) = await AgAsync(bench, "model", "use", "anthropic", "--effort", "ultra");

        Assert.Equal((ExitCodes.Usage, ExitCodes.Usage, ExitCodes.Usage), (effort, session, word));
        Assert.Contains(noSession.Errors, static line => line.Contains("--effort is chosen for a session", StringComparison.Ordinal));
    }

    [Theory]
    [InlineData("http://127.0.0.1:8080", ModelNetworks.Local)]
    [InlineData("http://localhost:1234", ModelNetworks.Local)]
    [InlineData("http://[::1]:8080", ModelNetworks.Local)]
    [InlineData("http://192.168.1.20:8080", ModelNetworks.Private)]
    [InlineData("http://100.101.102.103:8080", ModelNetworks.Private)]
    [InlineData("http://[fd00::20]:8080", ModelNetworks.Private)]
    [InlineData("https://openrouter.ai/api", ModelNetworks.Public)]
    [InlineData("http://gpu-box.lan:8080", ModelNetworks.Public)]
    public void Where_a_model_is_is_read_from_its_url_when_the_owner_does_not_say(string written, string network) =>
        Assert.Equal(network, ModelCommands.NetworkOf(new Uri(written)));

    [Fact]
    public void A_list_marks_the_model_in_use_and_shows_a_problem_cleaned()
    {
        var listed = new ModelListBody(
            [new ModelProfileBody("lan", ModelProtocols.OpenAiCompat, "qwen", 131_072, 32_768, Local: false, "http://192.168.1.20:8080", NeedsKey: false, 600_000, 60_000, Private: true)],
            InUse: "lan",
            Default: "lan",
            Effort: "xhigh",
            Problem: "'providers.json' is not valid: \u001b[31mbroken\u001b[0m.");

        string[] lines = [.. ModelCommands.Lines(listed)];

        Assert.StartsWith("* lan ", lines[0], StringComparison.Ordinal);
        Assert.Contains("131,072 tokens  your network", lines[0], StringComparison.Ordinal);
        Assert.Equal("new sessions: lan, effort xhigh", lines[1]);
        Assert.DoesNotContain('\u001b', lines[2]);
    }

    private static async Task<(int Exit, ScriptedTerminal Terminal)> AgAsync(HostBench bench, params string[] args)
    {
        ScriptedTerminal terminal = ScriptedTerminal.ApprovingHostControl();
        return (await RunTests.AgAsync(bench, terminal, offline: true, args), terminal);
    }
}
