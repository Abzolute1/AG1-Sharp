using Ag1.Desktop.Presentation.Spinner;
using Ag1.Testing;
using Microsoft.Extensions.Time.Testing;

namespace Ag1.Desktop.Tests.Spinner;

/// <summary>
/// The spinner's score (the owner's timing of 2026-12-03): turn 520 ms, rest 320, turn 520, rest 320, fold 1,020, rest 620, looping;
/// every beat starts and ends on the rest pose; a turn never undoes the one before it; a fixed seed gives the same sequence.
/// </summary>
public sealed class TesseractScoreTests
{
    [Fact]
    public void The_score_is_turn_hold_turn_hold_fold_hold_a_fifth_slower_than_the_first_cut()
    {
        (TesseractBeat, int)[] expected =
        [
            (TesseractBeat.Turn, 520), (TesseractBeat.Hold, 320), (TesseractBeat.Turn, 520), (TesseractBeat.Hold, 320), (TesseractBeat.Fold, 1_020), (TesseractBeat.Hold, 620),
        ];

        Assert.Equal(expected, Enumerable.Range(0, TesseractScore.BeatCount).Select(static index => TesseractScore.BeatAt(index)).Select(static beat => (beat.Beat, (int)beat.Length.TotalMilliseconds)));
        Assert.Equal(TimeSpan.FromMilliseconds(3_320), TesseractScore.Loop);
    }

    [Fact]
    public void The_easings_are_the_references_firm_and_soft_and_reach_their_ends_exactly()
    {
        Assert.Equal(0, TesseractScore.Firm(0));
        Assert.Equal(1, TesseractScore.Firm(1));
        Assert.Equal(0.5, TesseractScore.Firm(0.5), 12);
        Assert.Equal(8 * Math.Pow(0.25, 4), TesseractScore.Firm(0.25), 12);
        Assert.Equal(0, TesseractScore.Soft(0));
        Assert.Equal(1, TesseractScore.Soft(1));
        Assert.Equal(4 * Math.Pow(0.25, 3), TesseractScore.Soft(0.25), 12);
    }

    [Theory]
    [InlineData(0, 1)]
    [InlineData(1, -1)]
    [InlineData(2, 1)]
    public void Every_beat_starts_and_ends_on_the_rest_pose(int axis, int sign)
    {
        var turn = new TesseractTurn(axis, sign);
        foreach (TesseractBeat beat in Enum.GetValues<TesseractBeat>())
        {
            Assert.Equal(0, Segments.Distance(TesseractPose.Rest, TesseractScore.PoseOf(beat, turn, 0)), 12);
            Assert.True(Segments.Distance(TesseractPose.Rest, TesseractScore.PoseOf(beat, turn, 1)) < 1e-9, beat.ToString());
        }
    }

    [Fact]
    public void Stepped_by_its_clock_the_score_rests_at_every_beat_boundary_and_never_jumps()
    {
        FakeTimeProvider time = TestClock.Create();
        var score = new TesseractScore(new SeededRandomSource(7), time);
        TesseractPose before = score.Now();
        int beat = score.BeatIndex;
        int boundaries = 0;
        for (int ms = 1; ms <= 3 * 3_320; ms++)
        {
            time.Advance(TimeSpan.FromMilliseconds(1));
            TesseractPose now = score.Now();
            if (score.BeatIndex != beat)
            {
                // A beat just ended: the last frame of it and the first of the next both look like the rest pose.
                Assert.True(Segments.Distance(TesseractPose.Rest, now) < 0.01, $"at {ms} ms");
                Assert.True(Segments.Distance(TesseractPose.Rest, before) < 0.01, $"before {ms} ms");
                Assert.Equal(TimeSpan.FromMilliseconds(ms), score.BeatStart);
                (beat, boundaries) = (score.BeatIndex, boundaries + 1);
            }

            // One millisecond never moves a segment far.
            Assert.True(Segments.Distance(before, now) < 0.05, $"at {ms} ms");
            before = now;
        }

        Assert.Equal(18, boundaries);
    }

    [Fact]
    public void A_turn_never_undoes_the_one_before_it_and_every_axis_and_direction_comes()
    {
        FakeTimeProvider time = TestClock.Create();
        var score = new TesseractScore(new SeededRandomSource(11), time);
        List<TesseractTurn> turns = [score.Turn];
        int beat = score.BeatIndex;
        for (int step = 0; step < 400 * 6; step++)
        {
            time.Advance(TimeSpan.FromMilliseconds(80));
            _ = score.Now();
            if (score.BeatIndex != beat && score.Beat == TesseractBeat.Turn)
            {
                turns.Add(score.Turn);
            }

            beat = score.BeatIndex;
        }

        Assert.True(turns.Count > 100);
        for (int index = 1; index < turns.Count; index++)
        {
            Assert.False(turns[index - 1].Reverses(turns[index]), $"turn {index} undid the one before it");
        }

        Assert.Equal(6, turns.Distinct().Count());
    }

    [Fact]
    public void A_restart_skips_nothing_and_a_long_pause_skips_whole_loops()
    {
        FakeTimeProvider time = TestClock.Create();
        var score = new TesseractScore(new SeededRandomSource(3), time);
        time.Advance(TimeSpan.FromMilliseconds(600));
        _ = score.Now();
        Assert.Equal(TesseractBeat.Hold, score.Beat);

        score.Restart();
        Assert.Equal(TesseractBeat.Turn, score.Beat);
        Assert.Equal(0, score.Now().Progress);

        time.Advance(TimeSpan.FromHours(3) + TimeSpan.FromMilliseconds(100));
        TesseractPose late = score.Now();
        Assert.InRange(score.BeatIndex, 0, TesseractScore.BeatCount - 1);
        Assert.InRange(late.Progress, 0, 1);
    }

    [Fact]
    public void With_a_fixed_seed_the_sequence_is_the_same_every_time()
    {
        Assert.Equal(Run(42), Run(42));
        Assert.NotEqual(Run(42), Run(43));
    }

    private static List<TesseractPose> Run(ulong seed)
    {
        FakeTimeProvider time = TestClock.Create();
        var score = new TesseractScore(new SeededRandomSource(seed), time);
        var poses = new List<TesseractPose>();
        for (int step = 0; step < 500; step++)
        {
            time.Advance(TimeSpan.FromMilliseconds(37));
            poses.Add(score.Now());
        }

        return poses;
    }
}
