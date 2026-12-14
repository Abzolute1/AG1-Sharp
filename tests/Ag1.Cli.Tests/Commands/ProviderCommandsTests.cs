using Ag1.Cli.Tests.Support;
using Ag1.Host.Tests.Support;

namespace Ag1.Cli.Tests.Commands;

/// <summary>
/// <c>ag1s provider list|add|remove|check</c> (provider setup of 2026-12-03): every provider listed with whether it is connected; a key
/// typed without being shown and stored with no question asked, kept unchecked when the provider cannot be reached (here, offline) and
/// said so; its fingerprint shown, never the key; a key removed; and a key is never read from a pipe.
/// </summary>
public sealed class ProviderCommandsTests
{
    private const string Key = "sk-cli-provider-6b2f-0123456789";

    [Fact]
    public async Task A_typed_key_is_stored_without_a_question_shown_by_fingerprint_and_removed()
    {
        await using HostBench bench = await HostBench.StartAsync();
        var typing = new ScriptedTerminal { IsInteractive = true };
        foreach (char c in Key + "\r")
        {
            typing.Typed.Enqueue(c);
        }

        (int listed, ScriptedTerminal before) = await AgAsync(bench, "provider", "list");
        int added = await RunTests.AgAsync(bench, typing, offline: true, "provider", "add", "deepseek");
        (int checkedAgain, ScriptedTerminal check) = await AgAsync(bench, "provider", "check", "deepseek");
        (int removed, ScriptedTerminal removing) = await AgAsync(bench, "provider", "remove", "deepseek");

        Assert.Empty(before.Errors.Concat(typing.Errors).Concat(check.Errors).Concat(removing.Errors));
        Assert.Equal((ExitCodes.Success, ExitCodes.Success, ExitCodes.Success, ExitCodes.Success), (listed, added, checkedAgain, removed));
        Assert.Contains("anthropic", before.Output, StringComparison.Ordinal);
        Assert.Contains("openai-compatible", before.Output, StringComparison.Ordinal);
        Assert.Contains("no key", before.Output, StringComparison.Ordinal);
        Assert.Matches(@"deepseek\s+DeepSeek\s+connected \(key [0-9a-f]{8}\), untested, last check unreachable", typing.MainScreen);
        Assert.Contains("deepseek-v4-pro", typing.MainScreen, StringComparison.Ordinal);
        Assert.Contains("last check unreachable", check.Output, StringComparison.Ordinal);
        Assert.Contains("no key", removing.Output, StringComparison.Ordinal);
        Assert.DoesNotContain(Key, typing.Output, StringComparison.Ordinal);
        Assert.DoesNotContain(Key, typing.MainScreen, StringComparison.Ordinal);
        Assert.DoesNotContain("approved", typing.MainScreen, StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_key_is_never_read_without_a_console()
    {
        await using HostBench bench = await HostBench.StartAsync();
        var piped = new ScriptedTerminal { IsInteractive = false };

        int refused = await RunTests.AgAsync(bench, piped, offline: true, "provider", "add", "deepseek");
        (_, ScriptedTerminal listed) = await AgAsync(bench, "provider", "list");

        Assert.Equal(ExitCodes.Usage, refused);
        Assert.Equal(0, piped.KeysRead);
        Assert.Matches(@"deepseek\s+DeepSeek\s+no key", listed.Output);
    }

    private static async Task<(int Exit, ScriptedTerminal Terminal)> AgAsync(HostBench bench, params string[] args)
    {
        // An owner's console: a connection from one that is not interactive is an automation one, which may not touch keys.
        var terminal = new ScriptedTerminal { IsInteractive = true };
        return (await RunTests.AgAsync(bench, terminal, offline: true, args), terminal);
    }
}
