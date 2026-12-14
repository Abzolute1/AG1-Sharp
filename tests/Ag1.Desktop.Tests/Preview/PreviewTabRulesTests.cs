using Ag1.Desktop.Presentation.Conversation;
using Ag1.Desktop.Presentation.Preview;

namespace Ag1.Desktop.Tests.Preview;

/// <summary>
/// The rules under the preview's strip of tabs (2026-12-13): which calls of a chat's record are pages it showed, how a page's title is made
/// plain, which tabs are drawn and which wait in the "more" list, and the small file that keeps closed tabs and titles.
/// </summary>
public sealed class PreviewTabRulesTests
{
    [Fact]
    public void Only_opens_and_mockups_that_succeeded_are_pages_shown_each_once_in_the_order_first_opened()
    {
        TurnItem[] turns = PreviewTabsTests.Turns(
            (5, "preview", """{"action":"open","target":"site/index.html"}"""),
            (6, "preview", """{"action":"text"}"""),
            (7, "preview", """{"action":"open","target":"http://127.0.0.1:5173/"}"""),
            (8, "preview", """{"action":"open","target":"../secret.html"}"""),
            (9, "preview", """{"action":"open","target":"mockups/"}"""),
            (10, "mockup", """{"name":"home","html":"x"}"""),
            (11, "mockup", """{"name":"card","html":"x"}"""),
            (12, "preview", """{"action":"open","target":"site/index.html"}"""),
            (13, "preview", "not json"),
            (14, "read", """{"action":"open","target":"other.html"}"""));
        TurnItem failed = PreviewTabsTests.Turns((15, "preview", """{"action":"open","target":"failed.html"}"""))[0];
        failed = failed with { Answers = [failed.Answers[0] with { Calls = [failed.Answers[0].Calls![0] with { Outcome = "failed" }] }] };

        (IReadOnlyList<(string Key, long Stamp)> opens, int mockups) = PreviewTabOpens.Of([.. turns.Reverse(), failed]);

        Assert.Equal([("site/index.html", 12L), ("mockups/", 9L), (PreviewTabOpens.MockupsKey, 11L)], opens);
        Assert.Equal(2, mockups);
    }

    [Theory]
    [InlineData("Home", "Home")]
    [InlineData("  <h1>Big</h1>  & <b>bold</b> ", "<h1>Big</h1> & <b>bold</b>")]
    [InlineData("Line one\nline two\r\n\tthree", "Line one line two three")]
    [InlineData("[RLO]gnp.exe[ZWSP][NUL]x", "gnp.exe x")]
    [InlineData("[LS][PS]", "")]
    [InlineData(null, "")]
    public void A_title_is_plain_text_on_one_line(string? title, string plain) => Assert.Equal(plain, PreviewTabOpens.Plain(Named(title)));

    /// <summary>The invisible characters a title may hold, named in the data: right-to-left override, zero width space, NUL, line and paragraph separators.</summary>
    private static string? Named(string? title) => title?
        .Replace("[RLO]", "\u202E", StringComparison.Ordinal).Replace("[ZWSP]", "\u200B", StringComparison.Ordinal).Replace("[NUL]", "\u0000", StringComparison.Ordinal)
        .Replace("[LS]", "\u2028", StringComparison.Ordinal).Replace("[PS]", "\u2029", StringComparison.Ordinal);

    [Fact]
    public void A_long_title_ends_in_an_ellipsis()
    {
        string plain = PreviewTabOpens.Plain(new string('a', 500));

        Assert.Equal(PreviewTabOpens.LongestTitle, plain.Length);
        Assert.EndsWith("…", plain, StringComparison.Ordinal);
    }

    [Fact]
    public void Tabs_that_fit_are_all_drawn_and_past_that_the_rest_wait_in_the_more_list_with_the_shown_tab_always_drawn()
    {
        double[] widths = [90, 120, 120, 120, 120, 120];

        Assert.Equal("0 1 2 | ", Lists(PreviewTabFit.Split(widths[..3], 400, 32, 0)));
        Assert.Equal("0 1 2 | 3 4 5", Lists(PreviewTabFit.Split(widths, 400, 32, 1)));
        Assert.Equal("0 1 5 | 2 3 4", Lists(PreviewTabFit.Split(widths, 400, 32, 5)));

        // Narrower than any two tabs: the shown one alone, and the rest behind the button.
        Assert.Equal("3 | 0 1 2 4 5", Lists(PreviewTabFit.Split(widths, 150, 32, 3)));
        Assert.Equal("0 | 1 2 3 4 5", Lists(PreviewTabFit.Split(widths, 150, 32, -1)));

        static string Lists((IReadOnlyList<int> Drawn, IReadOnlyList<int> Listed) split) => string.Join(' ', split.Drawn) + " | " + string.Join(' ', split.Listed);
    }

    [Fact]
    public void The_kept_file_holds_closed_tabs_and_titles_and_a_bad_file_keeps_nothing()
    {
        string folder = Path.Combine(Path.GetTempPath(), "ag1-tab-memory-" + Convert.ToHexStringLower(System.Security.Cryptography.RandomNumberGenerator.GetBytes(6)));
        string file = Path.Combine(folder, "preview-tabs.json");
        try
        {
            PreviewTabMemory memory = PreviewTabMemory.Load(file);
            memory.Close("ses_a", "about.html", 20);
            memory.Title("ses_a", "site/index.html", "Home");
            memory.Title("../bad", "x.html", "Never");

            PreviewTabMemory read = PreviewTabMemory.Load(file);
            Assert.Equal((20L, "Home", (string?)null), (read.ClosedAt("ses_a", "about.html"), read.TitleOf("ses_a", "site/index.html"), read.TitleOf("../bad", "x.html")));
            read.Reopen("ses_a", "about.html");
            Assert.Null(PreviewTabMemory.Load(file).ClosedAt("ses_a", "about.html"));

            File.WriteAllText(file, """{"ses_a":{"closed":{"about.html":"not a number"},"titles":{"x.html":"<b>Hi</b>\n there"}}}""");
            PreviewTabMemory odd = PreviewTabMemory.Load(file);
            Assert.Equal(((long?)null, "<b>Hi</b> there"), (odd.ClosedAt("ses_a", "about.html"), odd.TitleOf("ses_a", "x.html")));
            File.WriteAllText(file, "{ not json");
            Assert.Null(PreviewTabMemory.Load(file).TitleOf("ses_a", "x.html"));
        }
        finally
        {
            Directory.Delete(folder, recursive: true);
        }
    }
}
