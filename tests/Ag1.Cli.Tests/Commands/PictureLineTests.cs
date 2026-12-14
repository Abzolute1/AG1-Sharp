using Ag1.Cli.Commands;
using Ag1.Cli.Tests.Support;
using Ag1.Contracts.Model;
using Ag1.Host.Tests.Support;

namespace Ag1.Cli.Tests.Commands;

/// <summary>
/// The pictures an answer names, on the command line (images out of 2026-12-05, row D-P8-110): a terminal draws none, so after the
/// answer one quiet line for each names its file, once, and says a web picture is not loaded; what came from the model is cleaned.
/// </summary>
public sealed class PictureLineTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task After_the_answer_one_line_names_each_picture_it_shows()
    {
        await using HostBench bench = await HostBench.StartAsync();
        string root = bench.NewDirectory();
        await bench.GrantAsync(root);
        string transcript = Path.Combine(bench.NewDirectory("inputs"), "t.jsonl");
        await File.WriteAllTextAsync(transcript, HostBench.Script(
            [new TextDelta("The chart: ![Sales](out/"), new TextDelta("chart.png) and ![logo](https://x.test/l.png)."), new Stop(StopReason.EndTurn)]), Ct);
        var terminal = new ScriptedTerminal { IsInteractive = true };

        int exit = await RunTests.AgAsync(bench, terminal, offline: true, "run", "--workspace", root, "--prompt", "Draw.", "--transcript", transcript);

        Assert.Equal(ExitCodes.Success, exit);
        int answer = terminal.Output.IndexOf("The chart:", StringComparison.Ordinal);
        int chart = terminal.Output.IndexOf("[picture Sales: out/chart.png]", StringComparison.Ordinal);
        int web = terminal.Output.IndexOf("[picture logo: https://x.test/l.png (web pictures are not loaded)]", StringComparison.Ordinal);
        Assert.True(answer >= 0 && chart > answer && web > chart, terminal.Output);
    }

    [Fact]
    public void Each_picture_is_named_once_its_words_cleaned_and_one_in_code_is_none()
    {
        IReadOnlyList<string> lines = TurnSession.PictureLines("![a](x.png) `![b](y.png)` ![a again](x.png) ![\u0007red\u001b](z.svg) ![](data:image/png;base64,AAAA)");

        Assert.Equal(["[picture a: x.png]", "[picture red: z.svg]", "[picture an embedded picture]"], lines, StringComparer.Ordinal);
        Assert.Empty(TurnSession.PictureLines("No pictures here."));
    }
}
