using System.Globalization;
using System.Text.Json;
using Ag1.Contracts.Events;
using Ag1.Contracts.Model;
using Ag1.Domain.Policy;
using Ag1.Domain.Providers;
using Ag1.Kernel.Context;
using Ag1.Kernel.Context.Compiler;
using Ag1.Kernel.Context.Working;
using Ag1.Kernel.Turns;

namespace Ag1.Kernel.Tests.Context.Properties;

/// <summary>
/// The harness states kept in place stand outside the working target (2026-12-11): on a wire that keeps every state where it was sent, the
/// target and its low-water mark measure the history that is not states, with the live state whole, exactly as on the wire that sends the
/// live state only; the states still count in full against the window, in the estimate and in what the owner is shown. The same scripted
/// session is run on a profile that keeps the states and on one that does not, through the scheduler as the turn loop runs it: every
/// place the target is applied decides alike on both.
/// </summary>
public sealed class StatesOffTargetTests
{
    [Fact]
    public async Task Where_states_are_kept_the_target_measures_what_it_measures_where_they_are_not()
    {
        // The pressure (ReductionPass.OverTarget), the low-water mark each rung stops at (AtLowWater, R6), the report (headroom, over the
        // target, whether a rewrite reached the low-water mark), the guard's hard limit within a turn, and what Auto and the guard read
        // back (WorkingRecord): a session on each profile, the same script.
        Run keeping = await RunAsync(keeps: true, churn: true);
        Run sending = await RunAsync(keeps: false, churn: true);
        Assert.Equal(sending.Compiled.Count, keeping.Compiled.Count);
        for (int at = 0; at < keeping.Compiled.Count; at++)
        {
            CompileStats kept = keeping.Compiled[at].Result!.Stats;
            CompileStats sent = sending.Compiled[at].Result!.Stats;
            string where = string.Create(CultureInfo.InvariantCulture, $"request {at + 1}");
            Assert.True(kept.TargetTokens == sent.InView, $"{where}: the target measures {kept.TargetTokens} where states are kept and {sent.InView} where they are not");
            Assert.True((kept.Headroom, kept.OverTargetTokens, kept.Rebase) == (sent.Headroom, sent.OverTargetTokens, sent.Rebase), $"{where}: the reports differ");
            Assert.Equal(0, sent.OffTarget);
            Assert.Equal(kept.InView - kept.OffTarget, kept.TargetTokens);
            Assert.Equal(keeping.Compiled[at].Compiled.Compile!.Working, sending.Compiled[at].Compiled.Compile!.Working);
        }

        // The same messages were reduced to the same rungs (a state leaves only with its answer, on both).
        Assert.Equal(sending.Rungs, keeping.Rungs);
        Assert.Equal(sending.Rewrites, keeping.Rewrites);
        Assert.Equal(
            (sending.Record.Working.AfterRewrite, sending.Record.Working.GrowthPerTurn, sending.Record.Working.LastReached, sending.Record.Working.Rewrites),
            (keeping.Record.Working.AfterRewrite, keeping.Record.Working.GrowthPerTurn, keeping.Record.Working.LastReached, keeping.Record.Working.Rewrites));

        // The session was under pressure on both: rewrites at a prompt boundary and by the guard within a turn, rounds pruned; and the
        // states were there, counted in full in the estimate the owner is shown and the window is checked with.
        Assert.Contains(RewriteTrigger.Headroom, keeping.Rewrites);
        Assert.Contains(RewriteTrigger.PromptBoundary, keeping.Rewrites);
        Assert.Contains(keeping.Rungs, static rung => rung.Rung == Rung.RoundPruned);
        Assert.True(keeping.Compiled.Max(static compiled => compiled.Result!.Stats.OffTarget) > 2_000, string.Create(CultureInfo.InvariantCulture, $"the session kept states of at most {keeping.Compiled.Max(static compiled => compiled.Result!.Stats.OffTarget)} tokens"));
        Assert.All(keeping.Compiled, static compiled => Assert.Equal(compiled.Result!.Stats.InView, compiled.Compiled.Stats.EstimatedTokens));
        Assert.All(keeping.Compiled, static compiled => Assert.Equal(compiled.Compiled.Stats.EstimatedTokens, compiled.Compiled.Compile!.View!.Total));
    }

    [Fact]
    public async Task At_the_edge_of_the_window_the_states_count_and_every_request_still_fits()
    {
        // A target as large as the window allows (the owner's own ceiling, at the usable room), and states that change whole with every
        // request: the target alone would let the states push the request over the window. The ladder holds the whole request under the
        // room the window leaves, so each fits with the output floor and the margin, without a summary.
        Run run = await RunAsync(keeps: true, window: 40_000, ceiling: WorkingSetting.MaxCeiling, turns: 2, requests: 14, resultLines: 6, churn: true);
        Assert.All(run.Compiled, compiled => Assert.True(RequestGate.Fits(compiled), string.Create(CultureInfo.InvariantCulture, $"a request of {compiled.Compiled.Stats.EstimatedTokens} tokens does not fit a window of {compiled.Memory.Window}")));
        Assert.Null(run.Record.Compaction);

        // The states took a large part of the window, and the target alone did not bring the request down: the room did.
        CompiledContext largest = run.Compiled.MaxBy(static compiled => compiled.Result!.Stats.OffTarget)!;
        Assert.True(largest.Result!.Stats.OffTarget * 4 > largest.Memory.Window, string.Create(CultureInfo.InvariantCulture, $"the states took only {largest.Result.Stats.OffTarget} tokens"));
        Assert.Contains(run.Compiled, static compiled => compiled.Result!.Stats is { Rebase: true } stats && stats.TargetTokens < stats.LowWater - 1_000);
        Assert.All(run.Compiled, static compiled => Assert.True(compiled.Result!.Stats.InView + compiled.Memory.Output + compiled.Memory.Margin <= compiled.Memory.Window));
    }

    /// <summary>One run of the script: every request as compiled, the rungs the messages other than states were moved to, the rewrites, the record.</summary>
    private sealed record Run(List<CompiledContext> Compiled, List<(long Seq, Rung Rung)> Rungs, List<RewriteTrigger> Rewrites, Ag1.Kernel.Sessions.SessionRecord Record);

    /// <summary>
    /// The script on a profile that keeps the states (a server on the owner's machine with a large window) or one that sends the live state
    /// only (the same server under <see cref="ProviderProfile.KeepsStatesFromWindow"/>); the compile's window is <paramref name="window"/> on both.
    /// </summary>
    private static async Task<Run> RunAsync(bool keeps, int window = 64_000, int ceiling = 9_000, int turns = 4, int requests = 9, int resultLines = 60, bool churn = false)
    {
        KernelOptions options = Simulation.OptionsFor(window, 8_192, ProviderProtocol.OpenAiCompat);
        ProviderProfile profile = keeps ? options.Provider : options.Provider with { ContextWindow = ProviderProfile.KeepsStatesFromWindow - 1 };
        var simulation = new Simulation(options with { Provider = profile, Working = new WorkingSetting(WorkingMode.Fixed, ceiling) });
        Assert.Equal(keeps, WireCounter.For(profile).WritesChangedLines);
        var compiled = new List<CompiledContext>();
        var rungs = new List<(long, Rung)>();
        var rewrites = new List<RewriteTrigger>();
        int step = 0;
        for (int turn = 0; turn < turns; turn++)
        {
            simulation.Prompt(string.Create(CultureInfo.InvariantCulture, $"Turn {turn}: build the next modules of the spec."));
            for (int request = 0; request < requests; request++)
            {
                CompiledContext one = await simulation.CompileScheduledAsync(State(step++, churn));
                Assert.Empty(RequestChecks.Problems(simulation, one));
                compiled.Add(one);
                rungs.AddRange(one.Events.OfType<ContextReduced>().SelectMany(static reduced => reduced.Entries).Select(static entry => (entry.MessageSeq, entry.Rung)));
                rewrites.AddRange(one.Events.OfType<ContextRebased>().Select(static rebased => rebased.Rewrite?.Trigger).OfType<RewriteTrigger>());
                simulation.Send(one);
                bool last = request == requests - 1;
                using JsonDocument read = JsonDocument.Parse(string.Create(CultureInfo.InvariantCulture, $$"""{"path":"src/m{{step}}.mjs"}"""));
                var call = new ToolCallBlock(string.Create(CultureInfo.InvariantCulture, $"c{step}"), "read", read.RootElement.Clone());
                string content = string.Concat(Enumerable.Range(0, resultLines).Select(line => string.Create(CultureInfo.InvariantCulture, $"m{step} line {line}: const value = compute({line}, {step});\n")));
                simulation.Answer(new AssistantMessage(last ? [new TextBlock("Done.")] : [new TextBlock("Reading."), call]), last ? [] : [call], _ => (content, false));
            }

            simulation.EndTurn();
        }

        // The states are messages of the branch on both profiles, so the positions in the ledger line up.
        return new Run(compiled, rungs, rewrites, simulation.Record);
    }

    /// <summary>
    /// The state of request <paramref name="step"/>: a list of 40 items of which the first are done; with <paramref name="churn"/>, every
    /// item names the request, so that every state differs from the one before it in every line and is kept whole.
    /// </summary>
    private static ContextTail State(int step, bool churn) =>
        new(SessionMode.Interactive, Tainted: false, [], Todos: [.. Enumerable.Range(1, 40).Select(item => string.Create(CultureInfo.InvariantCulture, $"tdo_{item} [{(item <= step ? "done" : "open")}] write module {item} of the spec and its tests{(churn ? $" (seen at request {step})" : string.Empty)}"))]);
}
