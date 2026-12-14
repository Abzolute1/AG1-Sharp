using System.Text;
using Ag1.ToolHost.Tools;

namespace Ag1.ToolHost.Tests.Tools;

/// <summary>
/// The end of a command's output as its result shows it (2026-12-11): read in the encoding the output's first bytes are in, UTF-16 as
/// <c>wsl --list</c> and <c>cmd /u</c> write it, or UTF-8; a unit cut in half where the kept end starts is left out.
/// </summary>
public sealed class OutputTailTests
{
    private const string Text = "distribution Ubuntu-24.04 (default)\r\ndistribution docker-desktop\r\n";

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void A_short_UTF16_output_with_or_without_its_byte_order_mark_is_its_text(bool mark)
    {
        byte[] output = [.. mark ? Encoding.Unicode.GetPreamble() : [], .. Encoding.Unicode.GetBytes(Text)];
        var tail = new OutputTail(64 * 1024);
        tail.Append(output);

        Assert.Equal(Text, tail.Text(output));
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    public void The_end_of_a_long_UTF16_output_is_read_from_a_whole_unit_whatever_byte_it_was_cut_at(int odd)
    {
        string long16 = string.Concat(Enumerable.Repeat(Text, 2_000));
        byte[] output = Encoding.Unicode.GetBytes(long16);
        var tail = new OutputTail((16 * 1024) + odd);
        tail.Append(output);

        string end = tail.Text(output.AsSpan(0, 4096));
        Assert.EndsWith(Text, end, StringComparison.Ordinal);
        Assert.EndsWith(end, long16, StringComparison.Ordinal);
    }

    [Fact]
    public void A_UTF8_output_is_read_as_before()
    {
        byte[] output = Encoding.UTF8.GetBytes("äöü build passed\n");
        var tail = new OutputTail(64 * 1024);
        tail.Append(output);

        Assert.Equal("äöü build passed\n", tail.Text(output));
        Assert.Equal("äöü build passed\n", tail.Text());
    }
}
