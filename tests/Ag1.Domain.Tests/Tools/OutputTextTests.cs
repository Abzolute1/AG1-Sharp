using System.Text;
using Ag1.Domain.Tools;

namespace Ag1.Domain.Tests.Tools;

/// <summary>What a command printed, as the model is shown it (2026-12-11): as a terminal shows it, never longer, never more lines.</summary>
public sealed class OutputTextTests
{
    private const char Mark = OutputText.Mark;

    [Theory]
    [InlineData("\u001b[31mred\u001b[0m", "red")]
    [InlineData("\u001b]0;a title\u0007text", "text")]
    [InlineData("\u001b]8;;http://x\u001b\\link\u001b]8;;\u001b\\", "link")]
    [InlineData("a\0\0\0b", "a�b")]
    [InlineData("tab\tand\nline\r\n", "tab\tand\nline\r\n")]
    [InlineData("cut \u001b[3", "cut ")]
    [InlineData("bell\u0007 and del\u007F", "bell� and del�")]
    public void Escape_sequences_are_left_out_and_a_run_of_control_characters_is_one_mark(string printed, string shown)
    {
        Assert.Equal(shown, OutputText.Clean(printed));
        Assert.True(OutputText.Clean(printed).Length <= printed.Length);
    }

    [Theory]
    [InlineData("10%\r50%\r100%", "100%")]
    [InlineData("10%\r50%\r100%\r", "100%")]
    [InlineData("step 1\r\nfetch 1%\rfetch done\r\n", "step 1\r\nfetch done\r\n")]
    [InlineData("\r\r", "")]
    public void A_line_written_over_shows_what_a_terminal_shows_last(string printed, string shown)
    {
        Assert.Equal(shown, OutputText.Terminal(printed));
        Assert.True(OutputText.Terminal(printed).Count(static one => one == '\n') <= printed.Count(static one => one == '\n'));
    }

    [Fact]
    public void The_encoding_of_an_output_is_UTF16_by_its_mark_or_by_its_zero_bytes_and_UTF8_otherwise()
    {
        const string Text = "distribution Ubuntu\r\n";
        Assert.Equal((Encoding.Unicode.CodePage, 0), Of(Encoding.Unicode.GetBytes(Text)));
        Assert.Equal((Encoding.Unicode.CodePage, 2), Of([0xFF, 0xFE, .. Encoding.Unicode.GetBytes(Text)]));
        Assert.Equal((Encoding.BigEndianUnicode.CodePage, 0), Of(Encoding.BigEndianUnicode.GetBytes(Text)));
        Assert.Equal((Encoding.UTF8.CodePage, 3), Of([0xEF, 0xBB, 0xBF, .. Encoding.UTF8.GetBytes(Text)]));
        Assert.Equal((Encoding.UTF8.CodePage, 0), Of(Encoding.UTF8.GetBytes(Text)));

        // A binary output with a few zero bytes is not taken for UTF-16.
        Assert.Equal((Encoding.UTF8.CodePage, 0), Of([.. Enumerable.Range(0, 64).Select(static at => (byte)(at % 5 == 0 ? 0 : 'a' + (at % 26)))]));
        Assert.Equal(Mark, OutputText.Clean("\0")[0]);
    }

    private static (int CodePage, int Preamble) Of(byte[] start) => (OutputText.Of(start, out int preamble).CodePage, preamble);
}
