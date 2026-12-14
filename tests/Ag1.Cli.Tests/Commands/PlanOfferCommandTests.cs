using Ag1.Cli.Tests.Support;
using Ag1.Contracts.Events;
using Ag1.Host.Tests.Support;
using Ag1.Testing.Models;

namespace Ag1.Cli.Tests.Commands;

/// <summary>
/// <c>ag1s plan offer [on|off]</c> and the harness's offer to plan a large goal first from the command line (2026-12-11): a run that starts
/// a large goal without <c>--plan-first</c> prints the card and the command that answers it; off, the goal starts as given.
/// </summary>
public sealed class PlanOfferCommandTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task A_large_goal_run_prints_the_harness_offer_and_its_answer_and_off_the_goal_starts()
    {
        await using HostBench bench = await HostBench.StartAsync();
        string root = bench.NewDirectory();
        await bench.GrantAsync(root);
        await File.WriteAllTextAsync(Path.Combine(root, "SPEC.md"), string.Concat(Enumerable.Repeat("rule\n", 450)), Ct);
        string inputs = bench.NewDirectory("inputs");
        string transcript = Path.Combine(inputs, "t.jsonl");
        await File.WriteAllTextAsync(transcript, HostBench.Script(ModelScript.Say("Working."), ModelScript.Say("Working."), ModelScript.Say("Working."), ModelScript.Say("Working.")), Ct);
        string[] run = ["run", "--workspace", root, "--goal", "Build what SPEC.md says", "--spec", "SPEC.md", "--transcript", transcript];

        var shown = new ScriptedTerminal();
        int showExit = await RunTests.AgAsync(bench, shown, offline: true, "plan", "offer");
        var offered = new ScriptedTerminal { IsInteractive = true };
        int offeredExit = await RunTests.AgAsync(bench, offered, offline: true, run);
        int goalsAfterOffer = (await bench.EventsAsync()).OfType<GoalStarted>().Count();
        var off = new ScriptedTerminal { IsInteractive = true };
        int offExit = await RunTests.AgAsync(bench, off, offline: true, "plan", "offer", "off");
        int startedExit = await RunTests.AgAsync(bench, new ScriptedTerminal { IsInteractive = true }, offline: true, run);

        Assert.Equal((ExitCodes.Success, ExitCodes.Success, ExitCodes.Success, ExitCodes.Success), (showExit, offeredExit, offExit, startedExit));
        Assert.StartsWith("The plan offer is on:", shown.Output, StringComparison.Ordinal);
        Assert.Contains("offer of the harness's, waiting for the owner", offered.Output, StringComparison.Ordinal);
        Assert.Contains("Its specification has 450 lines.", offered.Output, StringComparison.Ordinal);
        Assert.Contains("  1. Plan first\n  2. Start now", offered.Output, StringComparison.Ordinal);
        Assert.Contains("answer: ag1s session send ses_", offered.Output, StringComparison.Ordinal);
        Assert.Contains(" --prompt \"Plan first\"", offered.Output, StringComparison.Ordinal);
        Assert.Equal(0, goalsAfterOffer);
        Assert.StartsWith("The plan offer is off:", off.Output, StringComparison.Ordinal);
        Assert.Equal(GoalMode.Direct, Assert.Single((await bench.EventsAsync()).OfType<GoalStarted>()).Mode);
    }

    [Fact]
    public async Task With_no_plan_offer_a_large_goal_starts_at_once_and_without_it_the_card_is_shown()
    {
        await using HostBench bench = await HostBench.StartAsync();
        string root = bench.NewDirectory();
        await bench.GrantAsync(root);
        await File.WriteAllTextAsync(Path.Combine(root, "SPEC.md"), string.Concat(Enumerable.Repeat("rule\n", 450)), Ct);
        string inputs = bench.NewDirectory("inputs");
        string transcript = Path.Combine(inputs, "t.jsonl");
        await File.WriteAllTextAsync(transcript, HostBench.Script(ModelScript.Say("Working."), ModelScript.Say("Working."), ModelScript.Say("Working."), ModelScript.Say("Working.")), Ct);
        string[] run = ["run", "--workspace", root, "--goal", "Build what SPEC.md says", "--spec", "SPEC.md", "--transcript", transcript];

        var scripted = new ScriptedTerminal { IsInteractive = true };
        int scriptedExit = await RunTests.AgAsync(bench, scripted, offline: true, [.. run, "--no-plan-offer"]);
        IReadOnlyList<EventPayload> afterScript = await bench.EventsAsync();
        var offered = new ScriptedTerminal { IsInteractive = true };
        int offeredExit = await RunTests.AgAsync(bench, offered, offline: true, run);

        Assert.Equal((ExitCodes.Success, ExitCodes.Success), (scriptedExit, offeredExit));
        Assert.Equal(GoalMode.Direct, Assert.Single(afterScript.OfType<GoalStarted>()).Mode);
        Assert.Empty(afterScript.OfType<OfferMade>());
        Assert.DoesNotContain("offer of the harness's", scripted.Output, StringComparison.Ordinal);
        Assert.Contains("offer of the harness's, waiting for the owner", offered.Output, StringComparison.Ordinal);
    }
}
