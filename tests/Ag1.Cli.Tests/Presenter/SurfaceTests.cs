using Ag1.Cli.Terminal;

namespace Ag1.Cli.Tests.Presenter;

/// <summary>
/// Design spec AC-3.20, §7.10 rule 7: conversation text is stripped of terminal control sequences, so nothing
/// the model or a tool emits can switch screens, move the cursor, clear anything or draw a look-alike prompt.
/// </summary>
public sealed class SurfaceTests
{
    [Theory]
    [InlineData("plain text\nwith two lines\tand a tab", "plain text\nwith two lines\tand a tab")]
    [InlineData("\x1b[?1049h\x1b[2J\x1b[HAG1 Sharp asks for your approval", "AG1 Sharp asks for your approval")]
    [InlineData("before\x1b[31;1mred\x1b[0mafter", "beforeredafter")]
    [InlineData("\x1b]0;window title\atext", "text")]
    [InlineData("\x1b]8;;https://example.invalid\x1b\\link\x1b]8;;\x1b\\", "link")]
    [InlineData("\x1bPsecret\x1b\\shown", "shown")]
    [InlineData("gone\r\b\b\b\b\a\0\x7fnow", "gonenow")]
    [InlineData("\u009b2Jtext\u0085", "2Jtext")]
    [InlineData("abc\u202edcba\u2066x\u200b", "abcdcbax")]
    [InlineData("cut off \x1b", "cut off ")]
    [InlineData("cut off \x1b[12;", "cut off ")]
    [InlineData("cut off \x1b]0;never ended", "cut off ")]
    public void Conversation_text_keeps_its_letters_and_loses_every_control(string text, string expected)
    {
        string clean = Sanitizer.Clean(text);

        Assert.Equal(expected, clean);
        Assert.DoesNotContain(clean, static c => c is not ('\n' or '\t') && (char.IsControl(c) || Sanitizer.IsFormatControl(c)));
    }

    [Fact]
    public void Text_without_controls_is_returned_as_it_is()
    {
        const string Text = "Grüße, 世界 — nothing to remove here.\n\tNot even here.";

        Assert.Equal(Text, Sanitizer.Clean(Text));
        Assert.Same("one line", Sanitizer.Clean("one line"));
    }
}
