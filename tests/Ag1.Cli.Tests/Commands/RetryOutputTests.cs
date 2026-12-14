using Ag1.Cli.Tests.Support;
using Ag1.Contracts.Model;
using Ag1.Domain.Errors;
using Ag1.Host.Tests.Support;
using Ag1.Testing.Models;

namespace Ag1.Cli.Tests.Commands;

/// <summary>
/// A request that fails part-way and is sent again (audit 2026-12-02, P13): the terminal marks the cut answer and prints the answer
/// that stands once, where it used to print it twice, the second time after the cut text.
/// </summary>
public sealed class RetryOutputTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task The_answer_that_stands_is_printed_once_after_the_cut_one_is_marked()
    {
        await using HostBench bench = await HostBench.StartAsync();
        string root = bench.NewDirectory();
        await bench.GrantAsync(root);
        string transcript = Path.Combine(bench.NewDirectory("inputs"), "t.jsonl");
        await File.WriteAllTextAsync(transcript, HostBench.Script(
            [new TextDelta("Half an ans"), new Error(ErrorClass.Transient, "AG1-PRV-017")],
            ModelScript.Say("A whole answer.")), Ct);
        var terminal = new ScriptedTerminal { IsInteractive = true };

        int exit = await RunTests.AgAsync(bench, terminal, offline: true, "run", "--workspace", root, "--prompt", "Answer.", "--transcript", transcript);

        Assert.Equal(ExitCodes.Success, exit);
        int cut = terminal.Output.IndexOf("Half an ans", StringComparison.Ordinal);
        int note = terminal.Output.IndexOf("the answer was cut off", StringComparison.Ordinal);
        int whole = terminal.Output.IndexOf("A whole answer.", StringComparison.Ordinal);
        Assert.True(cut >= 0 && note > cut && whole > note, terminal.Output);
        Assert.Equal(whole, terminal.Output.LastIndexOf("A whole answer.", StringComparison.Ordinal));
    }
}
