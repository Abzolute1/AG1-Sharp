using Ag1.Desktop.Presentation.Shell;
using Ag1.Domain.Ports;

namespace Ag1.Desktop.Tests.Shell;

/// <summary>
/// The greeting's variety (the owner's of 2026-12-12, "so it doesn't show the exact same text each time"): about twelve lines for each
/// part of the day, a day's own lines only on its day and part of the day, none of the last eight shown again, across restarts too, and
/// a damaged history read as none. The clock and the random numbers are the test's own.
/// </summary>
public sealed class GreetingsTests
{
    // 2026-12-09 is a Wednesday, a day with no lines of its own.
    private static readonly DateTimeOffset Wednesday = new(2026, 12, 9, 0, 0, 0, TimeSpan.Zero);

    [Theory]
    [InlineData(4, DayPart.Night)]
    [InlineData(5, DayPart.Morning)]
    [InlineData(11, DayPart.Morning)]
    [InlineData(12, DayPart.Afternoon)]
    [InlineData(17, DayPart.Afternoon)]
    [InlineData(18, DayPart.Evening)]
    [InlineData(22, DayPart.Evening)]
    [InlineData(23, DayPart.Night)]
    [InlineData(0, DayPart.Night)]
    public void Each_hour_falls_in_its_part_of_the_day(int hour, DayPart part) => Assert.Equal(part, Greetings.PartOf(hour));

    [Fact]
    public void Every_part_of_the_day_has_twelve_lines_and_no_line_repeats_within_one()
    {
        foreach (IReadOnlyList<string> lines in (IReadOnlyList<string>[])[Greetings.Morning, Greetings.Afternoon, Greetings.Evening, Greetings.Night])
        {
            Assert.Equal(12, lines.Count);
            Assert.Equal(12, lines.Distinct(StringComparer.Ordinal).Count());
        }
    }

    [Fact]
    public void A_days_own_lines_join_only_on_that_day_and_part_of_the_day()
    {
        DateTimeOffset monday = Wednesday.AddDays(-2);
        Assert.Contains("Monday morning. What's first this week?", Greetings.For(monday.AddHours(9)), StringComparer.Ordinal);
        Assert.DoesNotContain("Monday morning. What's first this week?", Greetings.For(monday.AddHours(13)), StringComparer.Ordinal);
        Assert.DoesNotContain("Monday morning. What's first this week?", Greetings.For(Wednesday.AddHours(9)), StringComparer.Ordinal);

        DateTimeOffset friday = Wednesday.AddDays(2);
        Assert.Contains("Friday afternoon. What do we wrap up?", Greetings.For(friday.AddHours(15)), StringComparer.Ordinal);
        Assert.Contains("Friday evening. Anything to finish before the weekend?", Greetings.For(friday.AddHours(20)), StringComparer.Ordinal);
        Assert.DoesNotContain("Friday evening. Anything to finish before the weekend?", Greetings.For(friday.AddHours(23)), StringComparer.Ordinal);

        DateTimeOffset saturday = Wednesday.AddDays(3);
        DateTimeOffset sunday = Wednesday.AddDays(4);
        foreach (int hour in (int[])[5, 12, 22])
        {
            Assert.Contains("Weekend project?", Greetings.For(saturday.AddHours(hour)), StringComparer.Ordinal);
            Assert.Contains("The weekend. What are we tinkering with?", Greetings.For(sunday.AddHours(hour)), StringComparer.Ordinal);
        }

        Assert.DoesNotContain("Weekend project?", Greetings.For(saturday.AddHours(23)), StringComparer.Ordinal);
        Assert.DoesNotContain("Weekend project?", Greetings.For(friday.AddHours(20)), StringComparer.Ordinal);
        Assert.Contains("Sunday evening. Getting a head start?", Greetings.For(sunday.AddHours(19)), StringComparer.Ordinal);
        Assert.DoesNotContain("Sunday evening. Getting a head start?", Greetings.For(sunday.AddHours(15)), StringComparer.Ordinal);
        Assert.Equal(Greetings.Night, Greetings.For(Wednesday.AddHours(2)), StringComparer.Ordinal);
    }

    [Fact]
    public void No_line_comes_back_within_the_last_eight_over_many_draws_and_over_restarts()
    {
        string folder = Path.Combine(Path.GetTempPath(), "ag1s-greetings-" + Convert.ToHexStringLower(System.Security.Cryptography.RandomNumberGenerator.GetBytes(6)));
        string file = GreetingHistory.FileIn(folder);
        try
        {
            var random = new Counting();
            var shown = new List<string>();
            for (int restart = 0; restart < 20; restart++)
            {
                // Each restart reads the history the last one left.
                GreetingHistory history = GreetingHistory.Load(file);
                for (int draw = 0; draw < 10; draw++)
                {
                    string line = Greetings.Pick(Wednesday.AddHours(20), random, history.Recent);
                    history.Add(line);
                    shown.Add(line);
                }
            }

            for (int index = 0; index < shown.Count; index++)
            {
                Assert.DoesNotContain(shown[index], shown.Skip(Math.Max(0, index - GreetingHistory.Kept)).Take(index - Math.Max(0, index - GreetingHistory.Kept)), StringComparer.Ordinal);
            }

            Assert.Equal(GreetingHistory.Kept, File.ReadAllLines(file).Length);
            Assert.Equal(12, shown.Distinct(StringComparer.Ordinal).Count());
        }
        finally
        {
            Directory.Delete(folder, recursive: true);
        }
    }

    [Fact]
    public void A_damaged_or_missing_history_is_no_history_and_never_stops_a_line()
    {
        string folder = Path.Combine(Path.GetTempPath(), "ag1s-greetings-" + Convert.ToHexStringLower(System.Security.Cryptography.RandomNumberGenerator.GetBytes(6)));
        string file = GreetingHistory.FileIn(folder);
        try
        {
            Assert.Empty(GreetingHistory.Load(file).Recent);
            Directory.CreateDirectory(Path.GetDirectoryName(file)!);
            File.WriteAllBytes(file, [0, 1, 2, 0xFF, 0xFE, (byte)'\n', 7, 8]);
            GreetingHistory damaged = GreetingHistory.Load(file);
            Assert.Empty(damaged.Recent);

            File.WriteAllText(file, string.Concat(Enumerable.Range(0, 30).Select(static index => "Line " + index + "\n")) + new string('x', 500) + "\n");
            GreetingHistory trimmed = GreetingHistory.Load(file);
            Assert.Equal(GreetingHistory.Kept, trimmed.Recent.Count);
            Assert.Equal("Line 29", trimmed.Recent[^1]);

            // Every line recent: any but the last one shown.
            IReadOnlyList<string> all = Greetings.For(Wednesday.AddHours(9));
            Assert.NotEqual(all[^1], Greetings.Pick(Wednesday.AddHours(9), new Counting(), all), StringComparer.Ordinal);
            Assert.Contains(Greetings.Pick(Wednesday.AddHours(9), new Counting(), damaged.Recent), all, StringComparer.Ordinal);
        }
        finally
        {
            Directory.Delete(folder, recursive: true);
        }
    }

    /// <summary>Random numbers that count up, so that a pick that could repeat would.</summary>
    private sealed class Counting : IRandomSource
    {
        private uint _next;

        public void Fill(Span<byte> destination) => System.Buffers.Binary.BinaryPrimitives.WriteUInt32LittleEndian(destination, _next++ * 7);
    }
}
