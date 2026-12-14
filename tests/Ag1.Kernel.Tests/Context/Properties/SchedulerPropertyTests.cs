using System.Globalization;
using Ag1.Contracts.Events;
using Ag1.Contracts.Model;
using Ag1.Domain.Providers;
using Ag1.Kernel.Context;
using Ag1.Kernel.Context.Working;
using Ag1.Kernel.Turns;
using FsCheck.Xunit;

namespace Ag1.Kernel.Tests.Context.Properties;

/// <summary>
/// The context invariants under the rewrite scheduler and the working-memory modes (context pass 2B), on the real assembler: generated
/// sessions of several turns, every mode and a ceiling of the owner's, every wire, providers that cache and providers that do not, pauses
/// long enough for a hosted cache to go cold, restarts and compactions between turns. Every request is compiled as the turn loop compiles
/// it and checked against pass 1's invariants (<see cref="RequestChecks"/>), pass 2A's (I23 to I26) and pass 2B's (I27 to I31); every
/// request is compiled again by an assembler rebuilt from the record and the stored bytes alone, and must be the same request (CV-5,
/// and with it the working memory and Auto's decision: I29).
/// </summary>
public sealed class SchedulerPropertyTests
{
    private const string Replay = "(20261203,9913)";

    private static readonly int[] Windows = [36_000, 48_000, 64_000, 90_000, 200_000];

    private static readonly int[] Outputs = [1_024, 4_096, 8_192];

    [Property(MaxTest = 40, Replay = Replay, Arbitrary = [typeof(SessionCaseArbitrary)])]
    public async Task Every_request_under_the_scheduler_holds_the_context_invariants(SessionCase session)
    {
        var dice = new SessionDice(session.Seed);
        var simulation = new Simulation(Options(dice)) { Caches = dice.Chance(2) };
        int turns = dice.Next(3, 8);
        CompiledContext? previous = null;
        for (int turn = 0; turn < turns; turn++)
        {
            await BetweenTurnsAsync(simulation, dice, turn);
            simulation.Prompt($"Turn {turn}: " + dice.Text(dice.Next(10, 600)));
            int requests = dice.Next(1, 8);
            ModelRequest? before = null;
            for (int request = 0; request < requests; request++)
            {
                ContextTail tail = Tail(dice);
                int number = simulation.NextRequest;
                CompiledContext compiled = await simulation.CompileScheduledAsync(tail);
                if (!RequestGate.Fits(compiled))
                {
                    break;
                }

                string[] checks = [.. RequestChecks.Problems(simulation, compiled)];
                Assert.True(checks.Length == 0, string.Create(CultureInfo.InvariantCulture, $"seed {session.Seed}, request {simulation.Sent.Count + 1}: {string.Join("; ", checks)}"));

                // I5 (CV-5) and I29: an assembler rebuilt from the record and the stored bytes compiles the same request under the same plan.
                ContextAssembler rebuilt = await simulation.RebuiltAsync(simulation.Options, simulation.Assembler.Admitted, simulation.Assembler.Summary);
                CompiledContext again = rebuilt.Compile(tail, simulation.Options.MaxOutputTokens, simulation.Options.Effort, compiled.Compiled.TurnId, compiled.Compiled.Request, compiled.Plan);
                Assert.True(again.Digest == compiled.Digest && again.Compiled == compiled.Compiled, string.Create(CultureInfo.InvariantCulture, $"seed {session.Seed}, request {simulation.Sent.Count + 1}: a rebuilt assembler compiles another request"));

                simulation.Send(compiled);
                string[] problems =
                [
                    .. PassTwoChecks.Counted(simulation.Options.Provider, compiled),
                    .. PassTwoChecks.Recoverable(simulation, compiled),
                    .. PassTwoChecks.ReasoningKept(simulation, compiled),
                    .. PassTwoChecks.MarkersStand(simulation, previous, compiled),
                    .. PassThreeChecks.AppendOnly(before, compiled, number),
                    .. PassThreeChecks.Reached(compiled),
                    .. PassThreeChecks.Replayed(compiled),
                    .. PassThreeChecks.Summed(compiled),
                    .. PassThreeChecks.NeverWhole(compiled),
                ];
                Assert.True(problems.Length == 0, string.Create(CultureInfo.InvariantCulture, $"seed {session.Seed}, request {simulation.Sent.Count}: {string.Join("; ", problems)}"));
                previous = compiled;
                before = compiled.Request;
                AssistantMessage answer = dice.Answer(out IReadOnlyList<ToolCallBlock> calls);
                simulation.Answer(answer, calls, _ => (dice.ResultText(), dice.Chance(7)));
                if (calls.Count == 0)
                {
                    break;
                }

                // Now and then a tool runs longer than a hosted cache lives.
                simulation.Advance(TimeSpan.FromSeconds(dice.Chance(9) ? 400 : dice.Next(1, 60)));
            }

            simulation.EndTurn();
        }
    }

    /// <summary>A window, an output limit, a wire and a working memory: none, Auto, a fixed mode or a ceiling of the owner's.</summary>
    private static KernelOptions Options(SessionDice dice)
    {
        (int window, int output) = (Windows[dice.Next(0, Windows.Length)], Outputs[dice.Next(0, Outputs.Length)]);
        KernelOptions options = dice.Next(0, 3) switch
        {
            0 => Simulation.OptionsFor(window, output, ProviderProtocol.Anthropic),
            1 => Simulation.OptionsFor(window, output, ProviderProtocol.OpenAiCompat),
            _ => Simulation.ReplayingOptionsFor(window, output),
        };
        WorkingSetting? working = dice.Next(0, 6) switch
        {
            0 => null,
            1 => new WorkingSetting(WorkingMode.Lean),
            2 => new WorkingSetting(WorkingMode.Balanced),
            3 => new WorkingSetting(WorkingMode.Roomy),
            4 => new WorkingSetting(WorkingMode.Fixed, dice.Next(WorkingSetting.MinCeiling, window)),
            _ => WorkingSetting.Auto,
        };
        return options with { Working = working };
    }

    /// <summary>Between two turns: a pause, and sometimes a restart, a new configuration or a compaction.</summary>
    private static async Task BetweenTurnsAsync(Simulation simulation, SessionDice dice, int turn)
    {
        if (turn == 0)
        {
            return;
        }

        simulation.Advance(TimeSpan.FromSeconds(dice.Chance(3) ? 900 : dice.Next(5, 120)));
        switch (dice.Next(0, 8))
        {
            case 0:
                await simulation.RestartAsync(simulation.Options);
                break;
            case 1:
                await simulation.RestartAsync(Options(dice));
                break;
            case 2:
                simulation.Compact(dice.Next(500, 20_000));
                break;
            default:
                break;
        }
    }

    private static ContextTail Tail(SessionDice dice)
    {
        string[] Lines() => [.. Enumerable.Range(0, dice.Next(0, 3)).Select(_ => TailProjections.OneLine(dice.Text(dice.Next(1, 200))))];
        return new ContextTail(dice.Chance(3) ? Domain.Policy.SessionMode.Autonomous : Domain.Policy.SessionMode.Interactive, dice.Chance(4), [], Lines(), Lines(), Lines(), Inspection: Lines());
    }
}
