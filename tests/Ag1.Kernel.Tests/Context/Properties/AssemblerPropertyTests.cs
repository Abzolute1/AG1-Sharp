using System.Globalization;
using Ag1.Contracts.Model;
using Ag1.Domain.Policy;
using Ag1.Domain.Providers;
using Ag1.Kernel.Context;
using Ag1.Kernel.Turns;
using FsCheck;
using FsCheck.Fluent;
using FsCheck.Xunit;

namespace Ag1.Kernel.Tests.Context.Properties;

/// <summary>
/// The context invariants as properties of the real assembler, with its form store and the recorded renderers (audit 2026-12-02,
/// "bulletproof"). Each case is a generated session: several turns of answers with signed and opaque reasoning, parallel calls,
/// results of every size, error results, dense Unicode and look-alikes of the harness's own text; between turns the window, the
/// output limit or the provider's protocol changes, the session restarts from its stored bytes, or a compaction is activated. Every
/// request is checked against <see cref="RequestChecks"/>; every request is also compiled by an assembler rebuilt from the record and
/// the stored bytes alone, and must be the same request (CV-5); and none leaves that does not fit the window (V4).
/// </summary>
public sealed class AssemblerPropertyTests
{
    private const string Replay = "(20261203,4243)";
    private const int Cases = 40;

    /// <summary>Windows a profile with today's head may have: the smallest leaves a target of twice the head of every tool.</summary>
    private static readonly int[] Windows = [36_000, 40_000, 60_000, 120_000, 200_000];

    private static readonly int[] Outputs = [1_024, 4_096, 8_192];

    [Property(MaxTest = Cases, Replay = Replay, Arbitrary = [typeof(SessionCaseArbitrary)])]
    public async Task Every_request_of_a_generated_session_holds_the_context_invariants(SessionCase session)
    {
        var dice = new SessionDice(session.Seed);
        var simulation = new Simulation(Options(dice));
        int turns = dice.Next(2, 6);
        CompiledContext? previous = null;
        for (int turn = 0; turn < turns; turn++)
        {
            await BetweenTurnsAsync(simulation, dice, turn);
            simulation.Prompt($"Turn {turn}: " + dice.Text(dice.Next(10, 600)));
            int requests = dice.Next(1, 6);
            for (int request = 0; request < requests; request++)
            {
                ContextTail tail = Tail(dice);
                if (await CompiledAsync(simulation, tail, session.Seed) is not { } compiled)
                {
                    break;
                }

                simulation.Send(compiled);

                // Pass 2A (audit 2026-12-02, V8, X4, V16; the reasoning a provider requires back): I23 to I26.
                string[] problems =
                [
                    .. PassTwoChecks.Counted(simulation.Options.Provider, compiled),
                    .. PassTwoChecks.Recoverable(simulation, compiled),
                    .. PassTwoChecks.ReasoningKept(simulation, compiled),
                    .. PassTwoChecks.MarkersStand(simulation, previous, compiled),
                ];
                Assert.True(problems.Length == 0, string.Create(CultureInfo.InvariantCulture, $"seed {session.Seed}, request {simulation.Sent.Count}: {string.Join("; ", problems)}"));
                previous = compiled;
                AssistantMessage answer = dice.Answer(out IReadOnlyList<ToolCallBlock> calls);
                simulation.Answer(answer, calls, _ => (dice.ResultText(), dice.Chance(7)));
                if (calls.Count == 0)
                {
                    break;
                }
            }

            simulation.EndTurn();
        }
    }

    [Property(MaxTest = 500, Replay = Replay, Arbitrary = [typeof(SessionCaseArbitrary)])]
    public void Whatever_its_lines_say_a_tail_holds_one_section_of_each_kind_and_no_line_that_begins_like_the_harness(SessionCase session)
    {
        // V11: lines are given raw here, not through their projections, which escape them too.
        var dice = new SessionDice(session.Seed);
        string[] Lines() => [.. Enumerable.Range(0, dice.Next(0, 4)).Select(_ => dice.Text(dice.Next(1, 300)))];
        var tail = new ContextTail(SessionMode.Interactive, Tainted: false, Lines(), Lines(), Lines(), Lines(), Lines(), Lines(), Lines(), Lines(), Lines());

        string text = tail.Render();
        string[] lines = text.Split('\n');
        foreach (string section in new[] { "harness-state", "goal", "focus", "task_state", "todo", "leases", "episodes", "memory", "inspection" })
        {
            Assert.InRange(lines.Count(line => string.Equals(line, "<" + section + ">", StringComparison.Ordinal)), 0, 1);
            Assert.InRange(lines.Count(line => string.Equals(line, "</" + section + ">", StringComparison.Ordinal)), 0, 1);
        }

        Assert.Single(lines, static line => line.StartsWith("mode: ", StringComparison.Ordinal));
        Assert.Single(lines, static line => line.StartsWith("tainted: ", StringComparison.Ordinal));
        Assert.All(lines.Where(static line => !line.StartsWith('<')), static line => Assert.DoesNotContain('<', line));
    }

    /// <summary>A window, an output limit and a wire: Anthropic's, the OpenAI-compatible one, or one whose provider requires earlier reasoning back.</summary>
    private static KernelOptions Options(SessionDice dice)
    {
        (int window, int output) = (Windows[dice.Next(0, Windows.Length)], Outputs[dice.Next(0, Outputs.Length)]);
        return dice.Next(0, 3) switch
        {
            0 => Simulation.OptionsFor(window, output, ProviderProtocol.Anthropic),
            1 => Simulation.OptionsFor(window, output, ProviderProtocol.OpenAiCompat),
            _ => Simulation.ReplayingOptionsFor(window, output),
        };
    }

    /// <summary>Between two turns: sometimes a restart, a new configuration, or a compaction.</summary>
    private static async Task BetweenTurnsAsync(Simulation simulation, SessionDice dice, int turn)
    {
        if (turn == 0)
        {
            return;
        }

        switch (dice.Next(0, 6))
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

    /// <summary>
    /// The next request, checked; compacted first when it does not fit the window, as the turn loop does; null when it still does
    /// not, and then nothing is sent (V4).
    /// </summary>
    private static async Task<CompiledContext?> CompiledAsync(Simulation simulation, ContextTail tail, int seed)
    {
        CompiledContext compiled = simulation.Compile(tail);
        if (!RequestGate.Fits(compiled) && simulation.Compact(Math.Min(20_000, simulation.Options.Context.WindowTokens / 4)))
        {
            compiled = simulation.Compile(tail);
        }

        if (!RequestGate.Fits(compiled))
        {
            return null;
        }

        string[] problems = [.. RequestChecks.Problems(simulation, compiled)];
        Assert.True(problems.Length == 0, string.Create(CultureInfo.InvariantCulture, $"seed {seed}, request {simulation.Sent.Count + 1}: {string.Join("; ", problems)}"));

        // I5 (CV-5): an assembler rebuilt from the record and the stored bytes compiles the same request.
        ContextAssembler rebuilt = await simulation.RebuiltAsync(simulation.Options, simulation.Assembler.Admitted, simulation.Assembler.Summary);
        CompiledContext again = rebuilt.Compile(tail, simulation.Options.MaxOutputTokens, simulation.Options.Effort, compiled.Compiled.TurnId, compiled.Compiled.Request);
        Assert.True(again.Digest == compiled.Digest, string.Create(CultureInfo.InvariantCulture, $"seed {seed}, request {simulation.Sent.Count + 1}: a rebuilt assembler compiles another request"));
        Assert.Equal(compiled.Events.Count, again.Events.Count);
        return compiled;
    }

    private static ContextTail Tail(SessionDice dice)
    {
        string[] Lines() => [.. Enumerable.Range(0, dice.Next(0, 3)).Select(_ => TailProjections.OneLine(dice.Text(dice.Next(1, 200))))];
        return new ContextTail(dice.Chance(3) ? SessionMode.Autonomous : SessionMode.Interactive, dice.Chance(4), [], Lines(), Lines(), Lines(), Inspection: Lines());
    }
}
