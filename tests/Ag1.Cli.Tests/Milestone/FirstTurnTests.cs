using Ag1.Cli.Tests.Commands;
using Ag1.Cli.Tests.Support;
using Ag1.Contracts.Events;
using Ag1.Domain.Containment;
using Ag1.Domain.Ids;
using Ag1.Host.Tests.Support;
using Ag1.Journal;

namespace Ag1.Cli.Tests.Milestone;

/// <summary>
/// Design spec P3.1, AC-3.01: the first runnable milestone. <c>ag1s run</c> replays
/// <c>fixtures/transcripts/p3-first-turn.jsonl</c> on a copy of the sample workspace, through the real Host and
/// the native tool host in real tiers: a read, a contained command, and a write that is asked for, approved,
/// consumed once and journaled. The gate repeats this with the published executables.
/// </summary>
public sealed class FirstTurnTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    // Locked down since the access levels of 2026-12-03: the milestone counts one approval each for the command and the write.
    public async Task The_first_turn_runs_end_to_end_on_the_sample_workspace()
    {
        await using HostBench bench = await HostBench.StartAsync();
        string root = SampleWorkspace.CopyTo(bench.NewDirectory("sample"));
        await bench.GrantAsync(root);
        string approvals = Path.Combine(bench.NewDirectory("inputs"), "approve.txt");
        await File.WriteAllTextAsync(approvals, "approve\napprove\n", Ct);
        var terminal = new ScriptedTerminal { IsInteractive = true };

        int exit = await RunTests.AgAsync(
            bench, terminal, offline: true,
            "run", "--workspace", root, "--access", "locked-down", "--prompt", "Summarise this repository in NOTES.md.", "--transcript", ResponsesOnly.Of("first-turn", Path.GetDirectoryName(approvals)!), "--approve-script", approvals);

        Assert.Equal(ExitCodes.Success, exit);
        Assert.Equal("# Notes\n\nTally is a small calculator library.\n", await File.ReadAllTextAsync(Path.Combine(root, "NOTES.md"), Ct));
        Assert.EndsWith("Done.\n", terminal.Output, StringComparison.Ordinal);

        // The journal: each operation's start is committed before its outcome, in the tier it belongs in, with one approval each for the command and the write.
        IReadOnlyList<EventPayload> events = await bench.EventsAsync();
        List<EventPayload> order = [.. events];
        // The harness's own freshness checks (plan revision 38, S6) are not the model's operations; each succeeded, contained.
        HashSet<OperationId> checks = [.. events.OfType<OpProposed>().Where(static proposed => string.Equals(proposed.Kind, "context.freshness", StringComparison.Ordinal)).Select(static proposed => proposed.OperationId)];
        Assert.NotEmpty(checks);
        Assert.All(checks, check => Assert.Contains(events.OfType<OpSucceeded>(), done => done.OperationId == check));
        Assert.Equal(4, events.OfType<OpSucceeded>().Count(done => !checks.Contains(done.OperationId)));
        Assert.All(events.OfType<OpSucceeded>(), done => Assert.True(order.FindIndex(one => one is OpStarted started && started.OperationId == done.OperationId) < order.IndexOf(done)));
        Assert.Equal(2, events.OfType<ApprovalConsumed>().Count());
        Assert.Equal([ContainmentTier.ReadOnly, ContainmentTier.Write], events.OfType<ContainmentLaunched>().Select(static launched => launched.Tier).Distinct());
        Assert.Equal(TurnOutcome.EndTurn, events.OfType<TurnEnded>().Single().Outcome);
        JournalVerification verified = SqliteJournal.Verify(bench.Options.JournalDirectory, Ct);
        Assert.True(verified.IsValid, verified.Detail);
    }
}
