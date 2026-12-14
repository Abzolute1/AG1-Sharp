using System.Globalization;
using Ag1.Contracts.Events;
using Ag1.Contracts.Model;
using Ag1.Domain.Policy;
using Ag1.Domain.Providers;
using Ag1.Kernel.Context;
using Ag1.Kernel.Context.Working;
using Ag1.Kernel.Tests.Context.Properties;
using Ag1.Kernel.Turns;

namespace Ag1.Kernel.Tests.Context.Sweep;

/// <summary>
/// One long session of the offline sweep (context pass 2B): a scripted model works through many prompts on the owner's kind of model (a
/// local server, whose prompt cache lives until another prompt replaces it), every request compiled as the turn loop compiles it, under
/// the rewrite scheduler and one working-memory mode. Each tool result carries a fact; now and then the model needs an earlier fact, and
/// when the request does not show that result whole it reads it back from the store — a fetch-back. It measures rewrites, the share of
/// each request the provider's cache already held, the tokens in view, the fetch-backs and the summaries.
/// </summary>
internal static class SweepRun
{
    /// <summary>Runs <paramref name="turns"/> prompts at <paramref name="window"/> under <paramref name="working"/>.</summary>
    public static async Task<SweepResult> RunAsync(int window, WorkingSetting? working, int turns, int seed)
    {
        var dice = new SessionDice(seed);
        KernelOptions options = Simulation.OptionsFor(window, Math.Min(8_192, window / 8), ProviderProtocol.OpenAiCompat) with { Working = working };
        var simulation = new Simulation(options);
        var script = new SweepScript(dice);
        var views = new List<long>();
        (int rewrites, int summaries, long kept, long total, long previous) = (0, 0, 0L, 0L, 0L);
        for (int turn = 0; turn < turns; turn++)
        {
            simulation.Prompt(string.Create(CultureInfo.InvariantCulture, $"Prompt {turn}: ") + dice.Text(dice.Next(100, 800)));
            int requests = dice.Next(2, 7);
            for (int request = 0; request < requests; request++)
            {
                long? cut = simulation.Record.Compaction?.CutSeq;
                CompiledContext compiled = await simulation.CompileScheduledAsync(Tail());
                if (!RequestGate.Fits(compiled))
                {
                    throw new InvalidOperationException(string.Create(CultureInfo.InvariantCulture, $"window {window}, turn {turn}: a request does not fit"));
                }

                summaries += simulation.Record.Compaction?.CutSeq != cut ? 1 : 0;
                ContextRebased? rebased = compiled.Events.OfType<ContextRebased>().FirstOrDefault();
                long inView = compiled.Compiled.Stats.EstimatedTokens;
                rewrites += rebased?.Rewrite is not null ? 1 : 0;
                if (previous > 0)
                {
                    // The provider's cache holds the request before up to the first change: all of it unless this one rewrote.
                    kept += compiled.Compiled.Compile!.Rebase ? Math.Max(0, previous - (rebased?.Rewrite?.CacheLostTokens ?? previous)) : Math.Min(previous, inView);
                    total += inView;
                }

                previous = inView;
                views.Add(inView);
                simulation.Send(compiled);

                (List<AssistantBlock> blocks, Dictionary<string, (string Content, bool Error)> results) = script.Answer(compiled.Request, request == 0 && turn > 0, request == requests - 1);
                IReadOnlyList<ToolCallBlock> calls = [.. blocks.OfType<ToolCallBlock>()];
                simulation.Answer(new AssistantMessage(blocks), calls, call => results[call.Id]);
                if (calls.Count == 0)
                {
                    break;
                }
            }

            simulation.EndTurn();
            simulation.Advance(TimeSpan.FromSeconds(30));
        }

        long[] sorted = [.. views.Order()];
        return new SweepResult(
            window,
            working is null ? "model" : WorkingSetting.WordOf(working.Mode),
            turns,
            views.Count,
            rewrites,
            summaries,
            script.Fetches,
            total == 0 ? 1m : (decimal)kept / total,
            (long)views.Average(),
            sorted[(int)Math.Ceiling(sorted.Length * 0.95m) - 1],
            sorted[^1],
            simulation.Record.Working.Current?.Ceiling ?? 0);
    }

    private static ContextTail Tail() => new(SessionMode.Interactive, Tainted: false, []);

}
