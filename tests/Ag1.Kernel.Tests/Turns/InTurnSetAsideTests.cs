using System.Globalization;
using System.Text;
using Ag1.Contracts.Events;
using Ag1.Contracts.Model;
using Ag1.Kernel.Sessions;
using Ag1.Kernel.Tests.Support;
using Ag1.Kernel.Turns;
using Ag1.Testing.Models;

namespace Ag1.Kernel.Tests.Turns;

/// <summary>
/// The first live campaign with the owner's local model (2026-12-04): one answer that reads several large files at once, each under its
/// tool's own threshold but together more than the request can hold, sets the largest of those new results aside (head, map, end, and
/// the artifact that holds the whole) instead of ending the turn with <c>AG1-CTX-001</c>; what was already sent is not changed.
/// </summary>
public sealed class InTurnSetAsideTests
{
    private const int Files = 8;

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Eight_large_reads_in_one_answer_are_set_aside_as_needed_and_the_turn_goes_on()
    {
        (string Id, string Name, string Arguments)[] reads = [.. Enumerable.Range(1, Files).Select(static one => ("c" + one.ToString(CultureInfo.InvariantCulture), "read", $$"""{"path":"part{{one}}.txt"}"""))];
        await using KernelBench bench = await KernelBench.CreateAsync(ModelScript.Call(reads), ModelScript.Say("Done."));
        // A window of 75,000 tokens: the eight reads, about 70,000 with the request's head, leave less than the least room an answer is given,
        // 8,192, and the margin. In the window of 90,000 this test had, they fit with an answer of about 18,000 tokens since row D-P8-95, where
        // they did not when the whole output limit of 32,768 was kept free.
        bench.Options = bench.Options with { MaxOutputTokens = 32_768, Context = bench.Options.Context with { WindowTokens = 75_000 } };
        for (int one = 1; one <= Files; one++)
        {
            bench.Tools.Files[$"part{one}.txt"] = Text(one, 23_000);
        }

        SessionActor session = await bench.StartSessionAsync();

        TurnResult result = await session.PromptAsync("Read the eight parts.", Ct);

        Assert.Equal((TurnOutcome.EndTurn, 2, null), (result.Outcome, result.Requests, result.Error));
        IReadOnlyList<ToolResultMessage> told = bench.Model.Requests[1].ToolResults();
        Assert.Equal(Files, told.Count);
        // Only as many as needed are set aside; the rest are shown whole.
        int setAside = told.Count(static message => message.Content.Contains("artifact: art_", StringComparison.Ordinal));
        Assert.InRange(setAside, 1, Files - 1);
    }

    private static string Text(int file, int bytes)
    {
        var text = new StringBuilder();
        for (int line = 0; text.Length < bytes; line++)
        {
            text.Append(CultureInfo.InvariantCulture, $"line {line:D4} of part {file}: the quick brown fox jumps over the lazy dog\n");
        }

        return text.ToString();
    }
}
