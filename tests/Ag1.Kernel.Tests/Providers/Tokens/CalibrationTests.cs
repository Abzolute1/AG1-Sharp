using Ag1.Contracts.Events;
using Ag1.Contracts.Model;
using Ag1.Domain.Ids;
using Ag1.Domain.Primitives;
using Ag1.Kernel.Sessions;

namespace Ag1.Kernel.Tests.Providers.Tokens;

/// <summary>
/// AC-5.15's moving average and clamp (P5.4 contract 10; plan revision 65, design notes C1):
/// a scripted sequence of compiled estimates and counted input, applied to a session's record, with the numbers it must
/// give.
/// </summary>
public sealed class CalibrationTests
{
    private static readonly TurnId Turn = new(5);
    private static readonly Sha256Digest Digest = Sha256Digest.Compute([1, 2, 3]);

    [Fact]
    public void A_scripted_usage_sequence_gives_the_stated_moving_average()
    {
        var record = new CalibrationRecord();

        // s = 1500 / 1000 = 1.5: 1 + 0.2 × 0.5.
        Answer(record, 1, estimate: 1_000, actual: 1_500);
        Assert.Equal((1.1m, 1m, false), (record.Average, record.Effective, record.Drifted));

        // s = 500 / 1000 = 0.5: 1.1 + 0.2 × (0.5 − 1.1); a drift of 2 % of the factor in force.
        Answer(record, 2, estimate: 1_000, actual: 500);
        Assert.Equal((0.98m, false), (record.Average, record.Drifted));

        // s = 3: 0.98 + 0.2 × 2.02; a drift of 38.4 %, which a compile takes, rounded.
        Answer(record, 3, estimate: 1_000, actual: 3_000);
        Assert.Equal((1.384m, true, 1.384m, 3), (record.Average, record.Drifted, record.Taken, record.Samples));
    }

    [Fact]
    public void A_sample_is_the_count_against_the_estimate_before_the_factor_it_was_compiled_under()
    {
        var record = new CalibrationRecord();
        record.Apply(new ContextCalibrated(Turn, 1, 12_000));

        // Compiled under 1.2, the estimate of 1,200 stood for 1,000 by the heuristic: s = 1500 × 1.2 / 1200 = 1.5.
        Answer(record, 1, estimate: 1_200, actual: 1_500);

        Assert.Equal((1.1m, 1.2m), (record.Average, record.Effective));
    }

    [Fact]
    public void The_average_is_clamped_to_nine_and_to_one_half()
    {
        // The upper bound was 2.0, under which dense text was always counted short (audit 2026-12-02, V13); it is 9.0.
        var record = new CalibrationRecord();
        Answer(record, 1, estimate: 100, actual: 100_000);
        Assert.Equal(9.0m, record.Average);

        var low = new CalibrationRecord();
        decimal[] expected = [0.800002m, 0.6400036m, 0.51200488m, 0.5m];
        for (int request = 1; request <= expected.Length; request++)
        {
            Answer(low, request, estimate: 100_000, actual: 1);
            Assert.Equal(expected[request - 1], low.Average);
        }
    }

    [Fact]
    public void An_answer_without_usage_or_of_another_request_gives_no_sample()
    {
        var record = new CalibrationRecord();
        Answer(record, 1, estimate: 1_000, actual: 0);
        Answer(record, 2, estimate: 0, actual: 1_500);
        record.Apply(Compiled(3, 1_000));
        record.Apply(Responded(4, 3_000));
        record.Apply(Responded(3, 1_500));
        record.Apply(Responded(3, 3_000));

        Assert.Equal((1, 1.1m), (record.Samples, record.Average));
    }

    [Theory]
    [InlineData(13, 10, "1.3")]
    [InlineData(2, 3, "0.6667")]
    [InlineData(1_000, 3, "9")]
    [InlineData(1_000, 400, "2.5")]
    [InlineData(1, 1_000, "0.5")]
    public void A_seed_starts_the_average_and_the_factor_at_its_ratio_clamped_and_rounded(int exact, int estimated, string factor)
    {
        var record = new CalibrationRecord();
        record.Apply(new ContextCalibrationSeeded(Turn, exact, estimated));

        decimal expected = decimal.Parse(factor, System.Globalization.CultureInfo.InvariantCulture);
        Assert.Equal((expected, expected, true, 0), (record.Average, record.Effective, record.Started, record.Samples));
    }

    [Fact]
    public void Only_a_first_seed_before_any_compile_is_taken()
    {
        var seeded = new CalibrationRecord();
        seeded.Apply(new ContextCalibrationSeeded(Turn, 13, 10));
        seeded.Apply(new ContextCalibrationSeeded(Turn, 20, 10));

        var compiled = new CalibrationRecord();
        compiled.Apply(Compiled(1, 1_000));
        compiled.Apply(new ContextCalibrationSeeded(Turn, 13, 10));

        Assert.Equal((1.3m, 1.3m), (seeded.Average, seeded.Effective));
        Assert.Equal((1m, 1m, true), (compiled.Average, compiled.Effective, compiled.Started));
    }

    [Fact]
    public void The_drift_is_measured_against_the_factor_in_force()
    {
        var record = new CalibrationRecord();
        record.Apply(new ContextCalibrationSeeded(Turn, 15, 10));

        // Compiled under 1.5: s = 1400 × 1.5 / 1000 = 2.1, and 1.5 + 0.2 × 0.6 = 1.62, 8 % above 1.5, though 0.12 above it.
        Answer(record, 1, estimate: 1_000, actual: 1_400);
        Assert.Equal((1.62m, false), (record.Average, record.Drifted));

        // s = 1600 × 1.5 / 1000 = 2.4: 1.62 + 0.2 × 0.78 = 1.776, 18.4 % above 1.5.
        Answer(record, 2, estimate: 1_000, actual: 1_600);
        Assert.Equal((1.776m, true), (record.Average, record.Drifted));
    }

    [Fact]
    public void A_factor_that_is_taken_is_rounded_to_four_places_half_to_even()
    {
        Assert.Equal(1.2346m, CalibrationRecord.Round(1.23455m));
        Assert.Equal(1.2344m, CalibrationRecord.Round(1.23445m));
        Assert.Equal((0.5m, 7m, 9.0m), (CalibrationRecord.Round(0.1m), CalibrationRecord.Round(7m), CalibrationRecord.Round(12m)));
    }

    private static void Answer(CalibrationRecord record, int request, long estimate, int actual)
    {
        record.Apply(Compiled(request, estimate));
        record.Apply(Responded(request, actual));
    }

    private static ContextCompiled Compiled(int request, long estimate) =>
        new(Turn, request, Digest, new ContextStats(Messages: 1, HeadBytes: 10, HistoryBytes: 10, TailBytes: 10, estimate));

    private static TurnModelResponded Responded(int request, int actual) => new(Turn, request, Digest, 10, actual, 5, StopReason.EndTurn);
}
