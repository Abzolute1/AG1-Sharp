using Ag1.Domain.Errors;
using Ag1.Domain.Ports;
using Ag1.Domain.Providers;
using Ag1.Testing;

namespace Ag1.Domain.Tests.Retry;

/// <summary>
/// AC-5.07's policy (P5.4 contract 9; plan revision 64, design notes C1). The delays under
/// seed 42 are stated as numbers, computed outside this code from SplitMix64 and the formula.
/// </summary>
public sealed class RetryPolicyTests
{
    private static readonly DateTimeOffset Now = new(2026, 11, 21, 0, 0, 0, TimeSpan.Zero);

    private static readonly int[] JitterAttempts = [1, 3, 9];

    public static TheoryData<ErrorClass> Classes => [.. Enum.GetValues<ErrorClass>()];

    [Theory]
    [MemberData(nameof(Classes))]
    public void Only_a_transient_failure_is_retried(ErrorClass errorClass)
    {
        RetryDecision decision = RetryPolicy.Decide(1, errorClass, retryAfterMs: null, new SeededRandomSource(42));

        Assert.Equal(errorClass == ErrorClass.Transient, decision.Retries);
    }

    [Fact]
    public void Under_seed_42_a_request_waits_741_then_319_then_1114_ms_and_its_fourth_failure_surfaces()
    {
        var random = new SeededRandomSource(42);

        RetryDecision[] decisions = [.. Enumerable.Range(1, 5).Select(attempt => RetryPolicy.Decide(attempt, ErrorClass.Transient, retryAfterMs: null, random))];

        Assert.Equal(
            [RetryDecision.After(741), RetryDecision.After(319), RetryDecision.After(1_114), RetryDecision.GiveUp, RetryDecision.GiveUp],
            decisions);
    }

    [Fact]
    public void The_computed_delay_doubles_from_one_second_and_stops_at_sixty()
    {
        // The same first draw of seed 42, U = 0.7415..., against each attempt's ceiling.
        int[] delays = [.. Enumerable.Range(1, 11).Select(attempt => RetryPolicy.ComputedDelayMs(attempt, new SeededRandomSource(42)))];

        Assert.Equal([741, 1_483, 2_966, 5_932, 11_865, 23_730, 44_493, 44_493, 44_493, 44_493, 44_493], delays);
        Assert.Equal(44_493, RetryPolicy.ComputedDelayMs(int.MaxValue, new SeededRandomSource(42)));
    }

    [Fact]
    public void Full_jitter_spans_zero_to_just_below_the_ceiling()
    {
        Assert.Equal([0, 0, 0], JitterAttempts.Select(attempt => RetryPolicy.ComputedDelayMs(attempt, new FixedBytes(0x00))));
        Assert.Equal([999, 3_999, 59_999], JitterAttempts.Select(attempt => RetryPolicy.ComputedDelayMs(attempt, new FixedBytes(0xFF))));
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(120_000)]
    [InlineData(300_000)]
    public void A_retry_after_of_at_most_three_hundred_seconds_replaces_the_delay_and_draws_nothing(int asked)
    {
        var random = new CountingRandom();

        RetryDecision decision = RetryPolicy.Decide(2, ErrorClass.Transient, asked, random);

        Assert.Equal((RetryDecision.After(asked), 0), (decision, random.Draws));
    }

    [Fact]
    public void A_negative_wait_is_no_wait()
    {
        Assert.Equal(RetryDecision.After(0), RetryPolicy.Decide(1, ErrorClass.Transient, -5, new CountingRandom()));
    }

    [Theory]
    [InlineData(300_001)]
    [InlineData(int.MaxValue)]
    public void A_longer_retry_after_gives_up_at_once(int asked)
    {
        var random = new CountingRandom();

        Assert.Equal((RetryDecision.GiveUp, 0), (RetryPolicy.Decide(1, ErrorClass.Transient, asked, random), random.Draws));
    }

    [Theory]
    [InlineData(ErrorClass.External, 1)]
    [InlineData(ErrorClass.Capacity, 1)]
    [InlineData(ErrorClass.Transient, 4)]
    public void A_retry_after_retries_nothing_the_policy_would_not(ErrorClass errorClass, int failedAttempt)
    {
        var random = new CountingRandom();

        Assert.Equal((RetryDecision.GiveUp, 0), (RetryPolicy.Decide(failedAttempt, errorClass, 1_000, random), random.Draws));
    }

    [Fact]
    public void A_decision_draws_one_word_only_for_the_computed_delay()
    {
        var random = new CountingRandom();

        _ = RetryPolicy.Decide(1, ErrorClass.Transient, retryAfterMs: null, random);
        _ = RetryPolicy.Decide(1, ErrorClass.External, retryAfterMs: null, random);
        _ = RetryPolicy.Decide(4, ErrorClass.Transient, retryAfterMs: null, random);

        Assert.Equal(1, random.Draws);
    }

    [Fact]
    public void An_attempt_is_numbered_from_one()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => RetryPolicy.Decide(0, ErrorClass.Transient, null, new SeededRandomSource(42)));
        Assert.Throws<ArgumentOutOfRangeException>(() => RetryPolicy.Decide(0, ErrorClass.Transient, 1_000, new SeededRandomSource(42)));
        Assert.Throws<ArgumentOutOfRangeException>(() => RetryPolicy.Decide(0, ErrorClass.External, null, new SeededRandomSource(42)));
        Assert.Throws<ArgumentOutOfRangeException>(() => RetryPolicy.ComputedDelayMs(0, new SeededRandomSource(42)));
        Assert.Throws<ArgumentOutOfRangeException>(() => RetryDecision.After(-1));
    }

    [Theory]
    [InlineData("0", 0)]
    [InlineData("5", 5_000)]
    [InlineData(" 120\t", 120_000)]
    [InlineData("300", 300_000)]
    [InlineData("301", 301_000)]
    [InlineData("2147483", 2_147_483_000)]
    [InlineData("2147484", int.MaxValue)]
    [InlineData("99999999999999999999999", int.MaxValue)]
    public void Delta_seconds_are_read_as_milliseconds_and_kept_above_the_limit_for_the_policy_to_refuse(string value, int expected)
    {
        Assert.Equal(expected, RetryPolicy.ParseRetryAfterMs(value, Now));
    }

    [Theory]
    [InlineData("Sat, 21 Nov 2026 00:02:00 GMT", 120_000)]
    [InlineData("Saturday, 21-Nov-26 00:02:00 GMT", 120_000)]
    [InlineData("Sat Nov 21 00:02:00 2026", 120_000)]
    [InlineData("Sat, 21 Nov 2026 00:00:00 GMT", 0)]
    [InlineData("Fri, 20 Nov 2026 23:00:00 GMT", 0)]
    [InlineData("Sat, 21 Nov 2026 00:05:01 GMT", 301_000)]
    public void An_http_date_is_read_against_now_and_a_past_one_is_zero(string value, int expected)
    {
        Assert.Equal(expected, RetryPolicy.ParseRetryAfterMs(value, Now));
    }

    [Fact]
    public void Asctime_pads_its_day_with_a_space_and_a_date_is_rounded_up_to_the_millisecond()
    {
        Assert.Equal(30_000, RetryPolicy.ParseRetryAfterMs("Sun Nov  1 00:00:00 2026", new DateTimeOffset(2026, 10, 31, 23, 59, 30, TimeSpan.Zero)));
        Assert.Equal(1_000, RetryPolicy.ParseRetryAfterMs("Sat, 21 Nov 2026 00:00:01 GMT", Now.AddTicks(4_000)));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("  ")]
    [InlineData("-1")]
    [InlineData("+5")]
    [InlineData("1.5")]
    [InlineData("5s")]
    [InlineData("1e3")]
    [InlineData("١٢")]
    [InlineData("Sat, 21 Nov 2026 00:02:00 UTC")]
    [InlineData("2026-11-21T00:02:00Z")]
    [InlineData("tomorrow")]
    public void Anything_else_is_no_value(string? value)
    {
        Assert.Null(RetryPolicy.ParseRetryAfterMs(value, Now));
    }

    /// <summary>Every byte the same.</summary>
    private sealed class FixedBytes(byte value) : IRandomSource
    {
        public void Fill(Span<byte> destination) => destination.Fill(value);
    }

    /// <summary>Counts the draws; each is zeroes.</summary>
    private sealed class CountingRandom : IRandomSource
    {
        public int Draws { get; private set; }

        public void Fill(Span<byte> destination)
        {
            Draws++;
            destination.Clear();
        }
    }
}
