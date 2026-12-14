using Ag1.Cli.Tests.Support;
using Ag1.Host.Tests.Support;

namespace Ag1.Cli.Tests.Commands;

/// <summary>
/// <c>ag1s secret set|status|delete</c> (plan revision 130, design notes H9): a value typed without being
/// shown, stored after the Host's question, reported by fingerprint only, and deleted; a console is required to type one.
/// </summary>
public sealed class SecretCommandsTests
{
    private const string Value = "sk-test-cli-7f3a91";

    [Fact]
    public async Task A_typed_value_is_stored_after_the_question_shown_by_fingerprint_and_deleted()
    {
        await using HostBench bench = await HostBench.StartAsync();
        ScriptedTerminal typing = ScriptedTerminal.ApprovingHostControl();
        foreach (char c in Value + "\r")
        {
            typing.Typed.Enqueue(c);
        }

        int stored = await RunTests.AgAsync(bench, typing, offline: true, "secret", "set", "provider", "anthropic");
        (int checkedNow, ScriptedTerminal status) = await AgAsync(bench, "secret", "status", "provider", "anthropic");
        (int deleted, _) = await AgAsync(bench, "secret", "delete", "provider", "anthropic");
        (_, ScriptedTerminal after) = await AgAsync(bench, "secret", "status", "provider", "anthropic");

        Assert.Equal((ExitCodes.Success, ExitCodes.Success, ExitCodes.Success), (stored, checkedNow, deleted));
        Assert.Contains("approved: secret.set", typing.MainScreen, StringComparison.Ordinal);
        Assert.Matches(@"\nstored  provider/anthropic  fingerprint [0-9a-f]{8}\n", typing.MainScreen);
        Assert.Matches(@"^stored  provider/anthropic  fingerprint [0-9a-f]{8}\n", status.Output);
        Assert.Equal("absent  provider/anthropic\n", after.Output);
        Assert.DoesNotContain(Value, typing.Output, StringComparison.Ordinal);
        Assert.DoesNotContain(Value, typing.MainScreen, StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_value_is_never_read_without_a_console_nor_stored_when_left_with_escape()
    {
        await using HostBench bench = await HostBench.StartAsync();
        var piped = new ScriptedTerminal { IsInteractive = false };
        ScriptedTerminal leaving = ScriptedTerminal.ApprovingHostControl();
        leaving.Typed.Enqueue('x');
        leaving.Keys.Enqueue(ConsoleKey.Escape);

        int refused = await RunTests.AgAsync(bench, piped, offline: true, "secret", "set", "provider", "anthropic");
        int left = await RunTests.AgAsync(bench, leaving, offline: true, "secret", "set", "provider", "anthropic");
        (_, ScriptedTerminal status) = await AgAsync(bench, "secret", "status", "provider", "anthropic");

        Assert.Equal((ExitCodes.Usage, ExitCodes.Failure), (refused, left));
        Assert.Equal(0, piped.KeysRead);
        Assert.Equal("absent  provider/anthropic\n", status.Output);
    }

    private static async Task<(int Exit, ScriptedTerminal Terminal)> AgAsync(HostBench bench, params string[] args)
    {
        ScriptedTerminal terminal = ScriptedTerminal.ApprovingHostControl();
        return (await RunTests.AgAsync(bench, terminal, offline: true, args), terminal);
    }
}
