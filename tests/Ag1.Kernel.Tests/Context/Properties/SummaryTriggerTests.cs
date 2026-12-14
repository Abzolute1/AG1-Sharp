using System.Globalization;
using System.Text.Json;
using Ag1.Contracts.Model;
using Ag1.Domain.Policy;
using Ag1.Domain.Providers;
using Ag1.Kernel.Context;
using Ag1.Kernel.Context.Compiler;
using Ag1.Kernel.Tests.Support;
using Ag1.Kernel.Turns;
using Ag1.Testing;

namespace Ag1.Kernel.Tests.Context.Properties;

/// <summary>
/// Audit 2026-12-02, X7: summarising is the last resort on small windows too. The same generated sessions — reads, some just under a quarter
/// of the target so that they arrive whole and stay in the protected window — are run twice through the real assembler: once compacting as
/// pass 1 did, whenever R1 to R6 left a request over its target, and once as the turn loop does now, only above the trigger of R7. Counted
/// over 16k, 32k and 90k windows, the trigger summarises less, and on 32k it summarises strictly less, as the reference does by waiting for a
/// margin over the window. The counts are written to <c>artifacts/perf/context-summaries-*.txt</c> for the report.
/// </summary>
public sealed class SummaryTriggerTests
{
    private const int Sessions = 12;

    [Theory]
    [InlineData(16_000)]
    [InlineData(32_000)]
    [InlineData(90_000)]
    public void Over_generated_sessions_the_trigger_summarises_no_more_than_the_target_did_and_less_on_a_small_window(int window)
    {
        int byTarget = 0, byTrigger = 0, sent = 0;
        for (int seed = 1; seed <= Sessions; seed++)
        {
            byTarget += Run(window, seed, static compiled => compiled.Compiled.Compile is { OverTargetTokens: > 0 } || !RequestGate.Fits(compiled), ref sent);
            byTrigger += Run(window, seed, RequestGate.Summarises, ref sent);
        }

        string line = string.Create(CultureInfo.InvariantCulture, $"window {window}: {byTarget} summaries over the target (pass 1), {byTrigger} over the trigger, in {Sessions} sessions\n");
        string directory = Path.Combine(RepositoryPaths.Root, "artifacts", "perf");
        Directory.CreateDirectory(directory);
        File.WriteAllText(Path.Combine(directory, string.Create(CultureInfo.InvariantCulture, $"context-summaries-{window}.txt")), line);
        TestContext.Current.SendDiagnosticMessage(line);

        Assert.True(sent > 0);
        Assert.True(byTrigger <= byTarget, line);
        if (window == 32_000)
        {
            Assert.True(byTrigger < byTarget, line);
        }
    }

    /// <summary>One generated session, summarised whenever <paramref name="summarises"/> says; returns how many summaries were activated.</summary>
    private static int Run(int window, int seed, Func<CompiledContext, bool> summarises, ref int sent)
    {
        var dice = new SessionDice(seed);
        KernelOptions options = Simulation.OptionsFor(window, window < 20_000 ? 2_048 : 4_096, ProviderProtocol.OpenAiCompat);
        var simulation = new Simulation(options, window < 20_000 ? SurfaceCatalog.OfP3() : null);
        int whole = ((ContextBudget.From(options.Context, options.MaxOutputTokens).ResultCap - 150) * 3) - 400;
        int summaries = 0;
        for (int turn = 0; turn < 5; turn++)
        {
            simulation.Prompt($"Turn {turn}: " + dice.Text(dice.Next(20, 300)));
            for (int request = 0; request < 6; request++)
            {
                var tail = new ContextTail(SessionMode.Interactive, Tainted: false, []);
                CompiledContext compiled = simulation.Compile(tail);
                if (summarises(compiled) && simulation.Compact(Math.Min(20_000, window / 4)))
                {
                    summaries++;
                    compiled = simulation.Compile(tail);
                }

                if (!RequestGate.Fits(compiled))
                {
                    break;
                }

                simulation.Send(compiled);
                sent++;
                using JsonDocument read = JsonDocument.Parse("""{"path":"f.txt"}""");
                ToolCallBlock call = new(string.Create(CultureInfo.InvariantCulture, $"c{turn}_{request}"), "read", read.RootElement.Clone());
                bool last = request == 5;
                simulation.Answer(new AssistantMessage(last ? [new TextBlock("Done.")] : [new TextBlock("Reading."), call]), last ? [] : [call], _ => (dice.Chance(3) ? new string('w', whole) : dice.ResultText(), false));
                if (last)
                {
                    break;
                }
            }

            simulation.EndTurn();
        }

        return summaries;
    }
}
