using System.Globalization;
using Ag1.Desktop.Presentation.Conversation;
using Microsoft.Extensions.Time.Testing;

namespace Ag1.Desktop.Tests.Conversation;

/// <summary>
/// The live decode speed (the owner, 2026-12-05; row D-P8-114): the rate over a trailing second of the server's own counters, not the
/// request's average; a figure only when the view asks for it; one that falls and then goes when the counters stall; a new window when
/// they start again. The counters are test data in the shape llama.cpp's <c>timings</c> give them, a token every so many milliseconds of
/// its decode time, arriving as the fake clock moves the same way.
/// </summary>
public sealed class DecodeSpeedTests
{
    private const string Turn = "trn_a";

    [Fact]
    public void A_steady_stream_reads_its_own_rate_once_the_window_spans_enough_decode_time()
    {
        var time = new FakeTimeProvider();
        var speed = new DecodeSpeed(time);
        Assert.False(speed.IsActive);

        // 40 tokens a second: a token every 25 ms, the first at 0 as llama.cpp counts it.
        int generated = Decode(speed, time, from: 1, tokens: 8, everyMs: 25, startMicros: 0);
        Assert.True(speed.IsActive);
        Assert.Null(speed.Rate());

        Decode(speed, time, from: generated + 1, tokens: 72, everyMs: 25, startMicros: 8 * 25_000);
        Assert.Equal(40.0, speed.Rate()!.Value, precision: 6);
        speed.Tick();
        Assert.Equal(Figure(40.0), speed.Text);
    }

    [Fact]
    public void The_figure_follows_a_change_of_speed_within_a_second_where_the_average_would_not()
    {
        var time = new FakeTimeProvider();
        var speed = new DecodeSpeed(time);

        // Five seconds at 20 tokens a second, then two at 50: the average of the request is far below 50, the window is 50.
        int generated = Decode(speed, time, from: 1, tokens: 100, everyMs: 50, startMicros: 0);
        long micros = 100 * 50_000;
        Assert.Equal(20.0, speed.Rate()!.Value, precision: 6);
        Decode(speed, time, from: generated + 1, tokens: 100, everyMs: 20, startMicros: micros);
        long end = micros + (100 * 20_000) - 20_000;

        Assert.Equal(50.0, speed.Rate()!.Value, precision: 6);
        Assert.True(200 * 1_000_000.0 / end < 30, "the request's average stays far from the live figure");
    }

    [Fact]
    public void Reasoning_counts_as_decoded_tokens_and_a_counter_that_did_not_move_is_no_sample()
    {
        var time = new FakeTimeProvider();
        var speed = new DecodeSpeed(time);
        Decode(speed, time, from: 1, tokens: 60, everyMs: 25, startMicros: 0);
        double? before = speed.Rate();

        // The same figures again, as a chunk that brings no new token repeats them: nothing changes.
        speed.Sample(Turn, 60, 59 * 25_000);
        speed.Sample(Turn, 60, 59 * 25_000);
        Assert.Equal(before, speed.Rate());
    }

    [Fact]
    public void Counters_that_stall_make_the_figure_fall_and_then_go()
    {
        var time = new FakeTimeProvider();
        var speed = new DecodeSpeed(time);
        Decode(speed, time, from: 1, tokens: 80, everyMs: 25, startMicros: 0);
        speed.Tick();
        Assert.Equal(Figure(40.0), speed.Text);

        // Within the grace a pause between tokens changes nothing (the clock is already a token's time past the last sample).
        time.Advance(DecodeSpeed.Grace - TimeSpan.FromMilliseconds(25));
        speed.Tick();
        Assert.Equal(Figure(40.0), speed.Text);

        // Past it the stall is time of the window: one more second halves the figure.
        time.Advance(TimeSpan.FromSeconds(1));
        speed.Tick();
        Assert.Equal(Figure(20.0), speed.Text);

        time.Advance(DecodeSpeed.Gone - DecodeSpeed.Grace - TimeSpan.FromSeconds(1));
        speed.Tick();
        Assert.Equal(string.Empty, speed.Text);
        Assert.False(speed.IsActive);
    }

    [Fact]
    public void Counters_that_start_again_begin_a_new_window_and_another_turn_or_a_restart_says_nothing()
    {
        var time = new FakeTimeProvider();
        var speed = new DecodeSpeed(time);
        Decode(speed, time, from: 1, tokens: 80, everyMs: 25, startMicros: 0);

        // The next request of the turn, at 10 tokens a second: its counters start from 1 again.
        speed.Sample(Turn, 1, 0);
        Assert.Null(speed.Rate());
        Decode(speed, time, from: 2, tokens: 20, everyMs: 100, startMicros: 100_000);
        Assert.Equal(10.0, speed.Rate()!.Value, precision: 6);

        speed.Restart();
        Assert.Equal((false, string.Empty), (speed.IsActive, speed.Text));
        Assert.Null(speed.Rate());

        Decode(speed, time, from: 1, tokens: 40, everyMs: 25, startMicros: 0);
        speed.Sample("trn_b", 500, 9_000_000);
        Assert.Null(speed.Rate());
    }

    [Fact]
    public void While_the_prompt_is_read_and_for_a_provider_without_timings_there_is_no_figure()
    {
        var time = new FakeTimeProvider();
        var speed = new DecodeSpeed(time);

        // llama.cpp's timings before its first token: nothing decoded yet.
        speed.Sample(Turn, 0, 0);
        speed.Tick();
        Assert.Equal((false, string.Empty), (speed.IsActive, speed.Text));

        // A cloud provider sends no turn.rate at all: the view is never asked to tick, and a tick says nothing.
        var cloud = new DecodeSpeed(time);
        cloud.Tick();
        Assert.Equal((false, string.Empty), (cloud.IsActive, cloud.Text));
    }

    [Fact]
    public void A_sample_never_changes_the_figure_only_a_tick_does()
    {
        var time = new FakeTimeProvider();
        var speed = new DecodeSpeed(time);
        Decode(speed, time, from: 1, tokens: 80, everyMs: 25, startMicros: 0);
        speed.Tick();
        string said = speed.Text;
        int changes = 0;
        speed.PropertyChanged += (_, args) => changes += string.Equals(args.PropertyName, nameof(DecodeSpeed.Text), StringComparison.Ordinal) ? 1 : 0;

        // Faster tokens arrive: the figure stays until the next tick.
        Decode(speed, time, from: 81, tokens: 40, everyMs: 10, startMicros: 80 * 25_000);
        Assert.Equal((said, 0), (speed.Text, changes));
        speed.Tick();
        Assert.Equal(1, changes);
        Assert.NotEqual(said, speed.Text, StringComparer.Ordinal);
    }

    private static string Figure(double rate) => string.Create(CultureInfo.CurrentCulture, $"{rate:0.0} tok/s");

    /// <summary>Feeds <paramref name="tokens"/> samples, one token every <paramref name="everyMs"/> of decode time and of the clock; returns the last count.</summary>
    private static int Decode(DecodeSpeed speed, FakeTimeProvider time, int from, int tokens, int everyMs, long startMicros)
    {
        int generated = from - 1;
        for (int index = 0; index < tokens; index++)
        {
            generated = from + index;
            speed.Sample(Turn, generated, startMicros + (index * everyMs * 1_000L));
            time.Advance(TimeSpan.FromMilliseconds(everyMs));
        }

        return generated;
    }
}
