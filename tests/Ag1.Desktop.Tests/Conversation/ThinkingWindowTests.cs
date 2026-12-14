using Ag1.Desktop.Presentation.Conversation;
using Ag1.Desktop.Presentation.Design;
using Microsoft.Extensions.Time.Testing;

namespace Ag1.Desktop.Tests.Conversation;

/// <summary>
/// The window of the newest reasoning while the model thinks (row D-P8-123; the owner, 2026-12-05: "the thinking area needs to consist of
/// 4-5 whole lines with line 6 being faded and not scrolling. collapsing this thinking gets you to the last thinking line made."): its
/// lines and its fade, the tail it lays out of a long reasoning and how that tail moves on without changing what is shown, the ease of a
/// line moving up, and the collapse, kept apart from the fold of a finished reasoning. The texts are test data.
/// </summary>
public sealed class ThinkingWindowTests
{
    private const string Id = "trn_a";

    [Fact]
    public void The_window_grows_a_whole_line_at_a_time_to_five_whole_lines_and_a_faded_sixth()
    {
        Assert.Equal([0, 1, 2, 3, 4, 5, 6, 6, 6], Enumerable.Range(0, 9).Select(ThinkingWindow.Height));
        Assert.Equal([false, false, false, false, false, false, true, true], Enumerable.Range(0, 8).Select(ThinkingWindow.IsFaded));
        int[] laidOut = [0, 5, 6, 7, 20];
        Assert.Equal([0, 0, 0, 1, 14], laidOut.Select(ThinkingWindow.Above));
        Assert.Equal((5, 6), (ThinkingWindow.Whole, ThinkingWindow.Shown));

        // A laid-out height is read in whole lines, whatever the rounding of the pitch.
        double[] heights = [0, 18, 90, 108.4];
        Assert.Equal([0, 1, 5, 6], heights.Select(height => ThinkingWindow.Lines(height, 18)));
        Assert.Equal(4, ThinkingWindow.Lines(90, 22.5));
    }

    [Fact]
    public void The_fade_lies_over_the_oldest_shown_line_on_the_windows_edge()
    {
        Assert.Equal(WindowEdge.Top, ThinkingWindow.FadedEdge);
        Assert.Null(ThinkingWindow.Band(5, 18));

        // Six lines or more: the window's first line is the faded one, whatever lies above it out of sight.
        Assert.Equal((0d, 18d), ThinkingWindow.Band(6, 18));
        Assert.Equal((0d, 18d), ThinkingWindow.Band(40, 18));

        // Read the other way, the newest line fades at the window's foot: one argument.
        Assert.Equal((90d, 108d), ThinkingWindow.Band(9, 18, WindowEdge.Bottom));

        // Across the faded line: clear at the window's edge, the text's colour at the line's other edge.
        Assert.Equal((0d, 1d), ThinkingWindow.Across());
        Assert.Equal((1d, 0d), ThinkingWindow.Across(WindowEdge.Bottom));
    }

    [Fact]
    public void A_line_moves_up_by_an_ease_only_one_or_two_lines_at_a_time()
    {
        (int Before, int After)[] moves = [(3, 3), (3, 4), (3, 5), (3, 6), (4, 3), (-1, 4)];
        Assert.Equal([0, 1, 2, 0, 0, 0], moves.Select(static move => ThinkingWindow.SlideLines(move.Before, move.After)));
        Assert.InRange(ThinkingWindow.Slide, TimeSpan.FromMilliseconds(120), TimeSpan.FromMilliseconds(160));

        // The app's decelerating curve: from 0 to 1, never back, most of the way early.
        double[] eased = [.. Enumerable.Range(0, 21).Select(static step => ThinkingWindow.Ease(step / 20d))];
        Assert.Equal((0d, 1d), (eased[0], eased[^1]));
        Assert.All(eased.Zip(eased.Skip(1)), static pair => Assert.True(pair.Second >= pair.First));
        Assert.InRange(ThinkingWindow.Ease(0.5), 0.9, 1);
        Assert.Equal((0d, 1d), (ThinkingWindow.Ease(-1), ThinkingWindow.Ease(2)));
    }

    [Fact]
    public void The_window_shows_words_without_blank_lines_or_a_dangling_break()
    {
        Assert.Equal("The owner wants a drawing.\nI will start with the sun", ThinkingWindow.Text("  The owner wants a drawing. \r\n\r\n\n  I will start   with\tthe sun\n\n"));
        Assert.Equal(string.Empty, ThinkingWindow.Text(" \n\n "));
        Assert.Equal("One", ThinkingWindow.Text("One\n\n"));
    }

    [Fact]
    public void A_tail_moved_on_to_a_laid_out_lines_start_shows_exactly_the_rest_of_what_was_shown()
    {
        string raw = "  First words of it.\n\n\nThen   more words\tfollow here and\r\n there. " + Words(400) + "\n\n";
        string shown = ThinkingWindow.Text(raw);
        for (int index = 0; index < shown.Length; index++)
        {
            int at = ThinkingWindow.RawIndex(raw, index);
            string rest = shown[index] is ' ' or '\n' ? shown[(index + 1)..] : shown[index..];
            Assert.Equal(rest, ThinkingWindow.Text(raw.AsSpan(at)));
        }

        Assert.Equal(raw.Length, ThinkingWindow.RawIndex(raw, shown.Length));
    }

    [Fact]
    public void The_tail_of_a_long_reasoning_starts_at_a_word_and_is_certain_to_fill_the_window()
    {
        string raw = Words(20_000);
        int budget = ThinkingWindow.Budget(720, 13);

        // At 720 px of 13 px type no line holds more than 720 / 2.6 characters: the tail holds a line more than the window and the line above.
        Assert.Equal((ThinkingWindow.Kept + 1) * 277, budget);
        int start = ThinkingWindow.TailStart(raw, budget);
        Assert.True(start > 0 && raw[start - 1] == ' ' && raw[start] != ' ');
        string tail = ThinkingWindow.Text(raw.AsSpan(start));
        Assert.InRange(tail.Length, budget - 40, budget);
        Assert.EndsWith(ThinkingWindow.Text(raw)[^200..], tail, StringComparison.Ordinal);

        // A short reasoning is all of it; one without a break is cut where the budget falls.
        Assert.Equal(0, ThinkingWindow.TailStart("A short thought.", budget));
        string unbroken = new('x', 5_000);
        Assert.Equal(5_000 - budget, ThinkingWindow.TailStart(unbroken, budget));

        // A width not yet known reaches far enough for any window.
        Assert.True(ThinkingWindow.Budget(double.PositiveInfinity, 13) > ThinkingWindow.Budget(2_000, 13));
    }

    [Fact]
    public void While_it_arrives_the_header_collapses_the_window_to_the_newest_line_and_the_finished_fold_is_its_own()
    {
        var thoughts = new ThinkingFold();
        var transcript = new TranscriptViewModel(new FakeTimeProvider()) { Thoughts = thoughts };
        transcript.Apply([Open()]);
        transcript.Thinking(Id, "First thoughts.");
        ThinkingBlock first = transcript.Blocks.OfType<ThinkingBlock>().Single();

        // The window by default, and open.
        Assert.Equal((true, true, false), (first.IsWindowed, first.IsOpen, first.IsExpanded));

        // Collapsed while it arrives: the newest line; the choice is kept for the next, the finished fold untouched.
        first.Toggle();
        Assert.Equal((false, false, false, false, false), (first.IsWindowed, first.IsOpen, thoughts.Window, first.IsExpanded, thoughts.Open));
        first.Toggle();
        Assert.Equal((true, true), (first.IsWindowed, thoughts.Window));
        first.Toggle();

        // It ends: folded, as the finished fold says, and the header now opens its whole text.
        transcript.Text(Id, "An answer.");
        Assert.Equal((false, false), (first.IsArriving, first.IsOpen));
        first.Toggle();
        Assert.Equal((true, true, true, false), (first.IsExpanded, first.IsOpen, thoughts.Open, thoughts.Window));

        // The next reasoning starts collapsed while it arrives, as the owner left the last one.
        transcript.Thinking(Id, "Second thoughts.");
        ThinkingBlock second = transcript.Blocks.OfType<ThinkingBlock>().Last();
        Assert.NotSame(first, second);
        Assert.Equal((false, false, true), (second.IsWindowed, second.IsOpen, second.IsExpanded));
        Assert.Equal("Second thoughts.", second.Latest);
        Assert.Equal(("Second thoughts.", "thoughts.", 16), (second.From(0), second.From(7), second.Length));
        Assert.Equal(string.Empty, second.From(99));
    }

    [Fact]
    public void The_live_window_choice_is_kept_with_the_desktops_other_view_choices()
    {
        string file = Path.Combine(Path.GetTempPath(), "ag1s-thinking-window-" + Convert.ToHexStringLower(System.Security.Cryptography.RandomNumberGenerator.GetBytes(6)), "preferences.txt");
        try
        {
            DisplayPreferences first = DisplayPreferences.Load(file);
            Assert.True(first.ThinkingWindow);
            first.ThinkingWindow = false;

            DisplayPreferences read = DisplayPreferences.Load(file);
            Assert.Equal((false, false), (read.ThinkingWindow, read.ThinkingOpen));
            Assert.Contains("thinking.window=False", File.ReadAllText(file), StringComparison.Ordinal);
            read.ThinkingOpen = true;
            read.ThinkingWindow = true;
            DisplayPreferences again = DisplayPreferences.Load(file);
            Assert.Equal((true, true), (again.ThinkingWindow, again.ThinkingOpen));
            Assert.DoesNotContain("thinking.window", File.ReadAllText(file), StringComparison.Ordinal);
            Assert.True(DisplayPreferences.InMemory().ThinkingWindow);
        }
        finally
        {
            Directory.Delete(Path.GetDirectoryName(file)!, recursive: true);
        }
    }

    private static string Words(int count) =>
        string.Join(' ', Enumerable.Range(0, count).Select(static at => (at % 7) switch { 0 => "the", 1 => "planets", 2 => "orbit", 3 => "slowly,", 4 => "and", 5 => "I", _ => "draw" }));

    private static TurnItem Open() => new(Id, 10, "Sort the notes.", false, [], null, null);
}
