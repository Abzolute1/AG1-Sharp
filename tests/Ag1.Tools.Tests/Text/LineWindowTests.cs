using System.Text;
using Ag1.Tools.Text;

namespace Ag1.Tools.Tests.Text;

/// <summary>design spec P3.4 contract 8, §7.7 PA-8: <c>read</c> returns a range of numbered lines of a file of any size.</summary>
public sealed class LineWindowTests
{
    private static LineWindowResult Read(string content, int first = 1, int max = 2_000, int budget = 56 * 1024, int chunk = int.MaxValue)
    {
        byte[] bytes = Encoding.UTF8.GetBytes(content);
        var window = new LineWindow(first, max, budget);
        for (int at = 0; at < bytes.Length; at += Math.Min(chunk, bytes.Length - at))
        {
            window.Add(bytes.AsSpan(at, Math.Min(chunk, bytes.Length - at)));
        }

        return window.Complete();
    }

    [Fact]
    public void Lines_are_numbered_from_one_and_carriage_returns_are_not_part_of_them()
    {
        LineWindowResult result = Read("alpha\r\nbeta\n\ngamma");

        Assert.Equal("     1\talpha\n     2\tbeta\n     3\t\n     4\tgamma\n", result.Text);
        Assert.Equal((1, 4, 4, false, (int?)null), (result.FirstLine, result.LineCount, result.TotalLines, result.Truncated, result.NextOffset));
    }

    [Theory]
    [InlineData("", 0)]
    [InlineData("\n", 1)]
    [InlineData("a", 1)]
    [InlineData("a\n", 1)]
    [InlineData("a\nb", 2)]
    [InlineData("a\n\n", 2)]
    public void A_file_has_one_line_per_line_feed_and_one_more_for_text_after_the_last(string content, int lines) =>
        Assert.Equal(lines, Read(content).TotalLines);

    [Fact]
    public void A_range_in_the_middle_says_where_to_continue()
    {
        string content = string.Concat(Enumerable.Range(1, 10).Select(static n => $"line {n}\n"));

        LineWindowResult result = Read(content, first: 4, max: 3);

        Assert.Equal("     4\tline 4\n     5\tline 5\n     6\tline 6\n", result.Text);
        Assert.Equal((4, 3, 10, false, (int?)7), (result.FirstLine, result.LineCount, result.TotalLines, result.Truncated, result.NextOffset));
        Assert.Null(Read(content, first: 8, max: 3).NextOffset);
    }

    [Fact]
    public void An_offset_past_the_end_returns_no_line_and_the_number_of_lines()
    {
        LineWindowResult result = Read("a\nb\n", first: 5);

        Assert.Equal((string.Empty, 0, 0, 2, false, (int?)null), (result.Text, result.FirstLine, result.LineCount, result.TotalLines, result.Truncated, result.NextOffset));
    }

    [Fact]
    public void The_result_is_the_same_however_the_file_is_cut_into_pieces()
    {
        string content = "first line\r\nsecond — with é and 🙂\n\nlast without feed";
        LineWindowResult whole = Read(content);

        for (int chunk = 1; chunk <= 9; chunk++)
        {
            Assert.Equal(whole, Read(content, chunk: chunk));
        }
    }

    [Fact]
    public void Lines_that_do_not_fit_the_budget_are_left_for_the_next_call()
    {
        string content = string.Concat(Enumerable.Range(1, 100).Select(static n => $"{n:D3} xxxxxxxxxxxxxxxxxxxx\n"));

        LineWindowResult result = Read(content, budget: 320);

        Assert.Equal(10, result.LineCount);
        Assert.True(Encoding.UTF8.GetByteCount(result.Text) <= 320);
        Assert.Equal((true, (int?)11, 100), (result.Truncated, result.NextOffset, result.TotalLines));
    }

    [Fact]
    public void A_line_longer_than_4_KiB_is_cut_and_the_result_says_so()
    {
        string content = "short\n" + new string('x', 10_000) + "\nafter\n";

        LineWindowResult result = Read(content);

        string[] lines = result.Text.Split('\n', StringSplitOptions.RemoveEmptyEntries);
        Assert.Equal(3, lines.Length);
        Assert.EndsWith(" … [line cut: 10000 bytes]", lines[1], StringComparison.Ordinal);
        Assert.Equal(LineWindow.MaxLineBytes, lines[1].Count(static c => c == 'x'));
        Assert.Equal("     3\tafter", lines[2]);
        Assert.Equal((true, (int?)null), (result.Truncated, result.NextOffset));
    }

    [Fact]
    public void Bytes_that_are_not_UTF_8_are_shown_as_replacement_characters()
    {
        var window = new LineWindow(1, 10, 1_024);
        window.Add([0x61, 0xFF, 0x62, 0x0A]);

        Assert.Equal("     1\ta\uFFFDb\n", window.Complete().Text);
    }

    [Fact]
    public void A_window_starts_at_a_line_and_holds_at_least_one()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => new LineWindow(0, 1, 100));
        Assert.Throws<ArgumentOutOfRangeException>(() => new LineWindow(1, 0, 100));
        Assert.Equal((0, 2), (Read("a\nb\n", first: int.MaxValue - 1, max: int.MaxValue).LineCount, Read("a\nb\n", first: int.MaxValue - 1, max: int.MaxValue).TotalLines));
    }
}
