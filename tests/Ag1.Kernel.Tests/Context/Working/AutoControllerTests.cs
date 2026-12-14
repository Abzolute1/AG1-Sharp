using Ag1.Contracts.Events;
using Ag1.Kernel.Context.Working;
using FsCheck;
using FsCheck.Xunit;

namespace Ag1.Kernel.Tests.Context.Working;

/// <summary>
/// Auto's decision table (context pass 2B): the prior per model, the moves on reads back, quiet stretches and a slow server, the bounds,
/// the step, the dwell and the hysteresis; that it never alternates; and the low-water mark by what a rewrite costs.
/// </summary>
public sealed class AutoControllerTests
{
    /// <summary>The owner's local model: a 90K window, 32,768 tokens kept for the answer, the default margin.</summary>
    private static WorkingInputs Local(int turns = 1, long previous = 0, int sinceChange = 0, int fetchBacks = 0, int fetchTurns = 0, long growth = 0, long prefill = 0, bool free = false, int rewrites = 0) =>
        new(90_000, 32_768, 2_048, 7_900, AutoController.Prior(90_000, selfHosted: true), previous, turns, sinceChange, fetchBacks, fetchTurns, growth, prefill, CacheSeen: !free, free, rewrites);

    [Fact]
    public void Without_signals_the_ceiling_is_the_models_prior()
    {
        Assert.Equal(48_000, AutoController.Prior(90_000, selfHosted: true));
        Assert.Equal(64_000, AutoController.Prior(1_000_000, selfHosted: false));
        Assert.Equal(22_320, AutoController.Prior(36_000, selfHosted: true));
        Assert.Equal(16_000, AutoController.Prior(32_000, selfHosted: false));

        WorkingChoice first = AutoController.Decide(Local());
        Assert.Equal((WorkingMode.Auto, 48_000, WorkingReason.Prior), (first.Mode, first.Ceiling, first.Reason));
        Assert.Equal((int)(48_000 * 0.55m), first.LowWater);
    }

    [Fact]
    public void Many_reads_back_raise_the_ceiling_by_a_quarter_at_most_and_only_after_the_dwell()
    {
        WorkingChoice raised = AutoController.Decide(Local(turns: 6, previous: 40_000, sinceChange: 3, fetchBacks: 5, fetchTurns: 4));
        Assert.Equal((50_000, WorkingReason.FetchBacks), (raised.Ceiling, raised.Reason));

        WorkingChoice held = AutoController.Decide(Local(turns: 6, previous: 40_000, sinceChange: 2, fetchBacks: 5, fetchTurns: 4));
        Assert.Equal((40_000, WorkingReason.Hold), (held.Ceiling, held.Reason));

        // Never past the room the window leaves: 90,000 less the answer and the margin.
        WorkingChoice bounded = AutoController.Decide(Local(turns: 9, previous: 52_000, sinceChange: 4, fetchBacks: 9, fetchTurns: 6));
        Assert.Equal((55_184, WorkingReason.Room), (bounded.Ceiling, bounded.Reason));
    }

    [Fact]
    public void A_quiet_stretch_with_rewrites_lowers_the_ceiling_and_one_without_rewrites_does_not()
    {
        WorkingChoice lowered = AutoController.Decide(Local(turns: 12, previous: 48_000, sinceChange: 6, fetchBacks: 0, fetchTurns: 6, rewrites: 2));
        Assert.Equal((40_800, WorkingReason.Quiet), (lowered.Ceiling, lowered.Reason));

        WorkingChoice kept = AutoController.Decide(Local(turns: 12, previous: 48_000, sinceChange: 6, fetchBacks: 0, fetchTurns: 6, rewrites: 0));
        Assert.Equal((48_000, WorkingReason.Hold), (kept.Ceiling, kept.Reason));
    }

    [Fact]
    public void A_slow_server_lowers_the_ceiling_to_what_it_reads_in_ninety_seconds_and_rewrites_go_deeper()
    {
        WorkingChoice slow = AutoController.Decide(Local(turns: 5, previous: 48_000, sinceChange: 3, prefill: 450));
        Assert.Equal((40_500, WorkingReason.SlowPrefill), (slow.Ceiling, slow.Reason));
        Assert.Equal(20_250, slow.LowWater);
    }

    [Fact]
    public void The_low_water_mark_follows_what_a_rewrite_costs_and_leaves_three_prompts_of_growth()
    {
        Assert.Equal(33_600, AutoController.Decide(Local(free: true)).LowWater);
        Assert.Equal(26_400, AutoController.Decide(Local()).LowWater);
        Assert.Equal(24_000, AutoController.Decide(Local(growth: 8_000)).LowWater);
        Assert.Equal(19_200, AutoController.Decide(Local(growth: 20_000)).LowWater);
    }

    [Fact]
    public void A_move_of_less_than_five_percent_is_no_move()
    {
        WorkingChoice slight = AutoController.Decide(Local(turns: 5, previous: 48_000, sinceChange: 3, prefill: 520));
        Assert.Equal((48_000, WorkingReason.Hold), (slight.Ceiling, slight.Reason));
    }

    /// <summary>
    /// Whatever the signals, prompt by prompt: a move is at most a quarter of the ceiling, never comes within the dwell of the last one,
    /// stays within its bounds, and the direction never turns twice within the fetch window; the same inputs decide the same.
    /// </summary>
    [Property(MaxTest = 300, Replay = "(20261203,31)")]
    public void Auto_is_stable_bounded_and_deterministic(NonNegativeInt seed)
    {
        var random = new Properties.SessionDice(seed.Get);
        int window = new[] { 32_000, 48_000, 90_000, 200_000, 1_000_000 }[random.Next(0, 5)];
        bool local = random.Next(0, 2) == 0;
        long previous = 0;
        int sinceChange = 0;
        var history = new Queue<int>();
        var moves = new List<(int Turn, int Direction)>();
        for (int turn = 1; turn <= 40; turn++)
        {
            sinceChange++;
            history.Enqueue(random.Next(0, 4) == 0 ? random.Next(0, 4) : 0);
            if (history.Count > AutoController.FetchWindow)
            {
                history.Dequeue();
            }

            var inputs = new WorkingInputs(window, 8_192, 2_048, 7_900, AutoController.Prior(window, local), previous, turn, sinceChange, history.Sum(), history.Count, random.Next(0, 6_000), random.Next(0, 3) == 0 ? random.Next(100, 5_000) : 0, CacheSeen: true, random.Next(0, 2) == 0, random.Next(0, 3));
            WorkingChoice choice = AutoController.Decide(inputs);
            Assert.Equal(choice, AutoController.Decide(inputs));
            Assert.InRange(choice.LowWater, (int)(choice.Ceiling * 0.40m), (int)(choice.Ceiling * 0.80m));
            Assert.InRange(choice.Ceiling, 1, window - 8_192 - 2_048);
            if (previous > 0 && choice.Ceiling != previous && choice.Reason != WorkingReason.Room)
            {
                Assert.True(Math.Abs(choice.Ceiling - previous) <= (previous / 4) + 1, $"turn {turn}: {previous} to {choice.Ceiling}");
                Assert.True(sinceChange >= AutoController.Dwell, $"turn {turn}: moved {sinceChange} prompts after the last move");
                moves.Add((turn, Math.Sign(choice.Ceiling - previous)));
            }

            if (choice.Ceiling != previous)
            {
                sinceChange = 0;
            }

            previous = choice.Ceiling;
        }

        for (int at = 2; at < moves.Count; at++)
        {
            bool turnedTwice = moves[at].Direction != moves[at - 1].Direction && moves[at - 1].Direction != moves[at - 2].Direction;
            Assert.False(turnedTwice && moves[at].Turn - moves[at - 2].Turn < AutoController.FetchWindow, $"the ceiling turned twice between turns {moves[at - 2].Turn} and {moves[at].Turn}");
        }
    }
}
