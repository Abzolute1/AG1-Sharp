using System.Globalization;
using Ag1.Contracts.Ipc;
using Ag1.Desktop.Presentation.Design;
using Ag1.Desktop.UiTests.Support;
using Ag1.Domain.Ids;
using Ag1.Domain.Ports;
using Ag1.Testing;
using Windows.Win32.UI.Accessibility;

namespace Ag1.Desktop.UiTests.Conversation;

/// <summary>
/// The window of the newest reasoning while the model thinks (row D-P8-123; the owner, 2026-12-05: "the thinking area needs to consist of
/// 4-5 whole lines with line 6 being faded and not scrolling. collapsing this thinking gets you to the last thinking line made."), in an
/// unseen window against a scripted Host that streams a turn's reasoning in pieces. The window starts one line tall and grows a whole line
/// at a time to six lines, five whole and the oldest faded, and no further; at every step its height is a whole number of lines and no
/// scrollbar is in it. Its header (UI Automation's Invoke: no pointer moves) collapses it to the newest line, a choice the desktop keeps,
/// and brings it back. Once the model writes, the reasoning is folded as before and unfolds to its whole text at its natural height. The
/// window is kept in <c>artifacts/polish</c>: six lines, two lines, and collapsed.
/// </summary>
[Collection(SerialTiming.Name)]
public sealed class ThinkingWindowUiTests
{
    private const string Live = "conversation.live.now";

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task While_the_model_thinks_its_newest_lines_grow_a_whole_line_at_a_time_to_five_and_a_faded_sixth_and_collapse_to_one()
    {
        var scene = new BoardScene(TimeProvider.System.GetUtcNow());
        TurnId turn = TurnId.New(new UuidV7IdSource(TimeProvider.System));
        var open = new ConversationTurnBody(turn, 100, "Can you draw our solar system as an SVG, detailed enough for a book?", PromptTruncated: false, [], StartedUtc: TimeProvider.System.GetUtcNow());
        await using ScriptedHost host = ScriptedHost.Start(scripted =>
        {
            scene.Serve(scripted);
            scripted.Answer(UiMethods.ConversationRead, new ConversationBody([open], More: false));
        });
        Preview.BoardApp.Window(host.DataDirectory, 1600, 1000);
        await using DesktopApp app = await DesktopApp.LaunchAsync(host.DataDirectory, Ct);
        (await app.ElementAsync("sidebar.session." + TypedId.Format(scene.Tidy), Ct)).Select();
        _ = await app.ElementAsync(Live, Ct);

        List<double> heights = await GrowAsync(host, app, scene, turn);

        // A last short word, so the window rests on six lines; then it is kept.
        await host.SendAsync(UiMethods.TurnThinking, new TurnTextBody(scene.Tidy, turn, " ok"));
        IReadOnlyList<Element> rested = await app.UntilAsync(static shown => shown.Any(element => IsWindow(element) && element.Name.EndsWith(" ok", StringComparison.Ordinal)), "the window at rest", Ct);
        Element six = rested.First(IsWindow);
        heights.Add(Height(six));
        Keep(app, "thinking-window");
        Element header = rested.First(static element => element.AutomationId.StartsWith("conversation.thinking.", StringComparison.Ordinal) && element.AutomationId.EndsWith(".live1", StringComparison.Ordinal));
        Assert.DoesNotContain(rested, static element => string.Equals(element.AutomationId, Live, StringComparison.Ordinal));

        // Collapsed by its header: the newest line alone, one line tall, the choice kept.
        header.Invoke();
        IReadOnlyList<Element> collapsed = await app.UntilAsync(static shown => shown.Any(static element => element.AutomationId.EndsWith(".latest", StringComparison.Ordinal)) && !shown.Any(IsWindow), "the newest line alone", Ct);
        Element latest = collapsed.First(static element => element.AutomationId.EndsWith(".latest", StringComparison.Ordinal));
        Assert.EndsWith(" ok", latest.Name, StringComparison.Ordinal);
        Assert.Contains("thinking.window=False", await File.ReadAllTextAsync(DisplayPreferences.FileIn(host.DataDirectory), Ct), StringComparison.Ordinal);
        Keep(app, "thinking-collapsed");

        // The line pitch, read from the window at its tallest, six lines, more exactly than one whole pixel of a single line gives it; the
        // newest line alone and the window's first line are each one of it. Every height was a whole number of lines; the window grew one
        // line at a time from one to six, and never past six.
        double pitch = heights.Max() / 6;
        Assert.InRange(Height(latest), pitch - 1.5, pitch + 1.5);
        Assert.InRange(heights[0], pitch - 1.5, pitch + 1.5);
        int[] counted = [.. heights.Select(height => Lines(height, pitch))];
        Assert.All(heights.Zip(counted), pair => Assert.InRange(pair.First, (pair.Second * pitch) - 1.5, (pair.Second * pitch) + 1.5));
        Assert.Equal(1, counted[0]);
        Assert.All(counted.Zip(counted.Skip(1)), static pair => Assert.InRange(pair.Second - pair.First, 0, 1));
        Assert.Equal([1, 2, 3, 4, 5, 6], counted.Distinct().Order());
        Assert.Equal(6, counted[^1]);

        // And back: the window again, six lines, the choice kept.
        header.Invoke();
        IReadOnlyList<Element> again = await app.UntilAsync(static shown => shown.Any(IsWindow) && !shown.Any(static element => element.AutomationId.EndsWith(".latest", StringComparison.Ordinal)), "the window again", Ct);
        Assert.Equal(6, Lines(Height(again.First(IsWindow)), pitch));
        Assert.DoesNotContain("thinking.window", await File.ReadAllTextAsync(DisplayPreferences.FileIn(host.DataDirectory), Ct), StringComparison.Ordinal);

        // The model writes: the reasoning has ended, folded as before, and unfolds to all of it at its natural height.
        await host.SendAsync(UiMethods.TurnText, new TurnTextBody(scene.Tidy, turn, "Here is the drawing."));
        IReadOnlyList<Element> ended = await app.UntilAsync(static shown => shown.Any(static element => string.Equals(element.AutomationId, Live, StringComparison.Ordinal) && string.Equals(element.Name, "Writing", StringComparison.Ordinal)), "the running line again", Ct);
        Assert.DoesNotContain(ended, static element => IsWindow(element) || element.AutomationId.EndsWith(".latest", StringComparison.Ordinal) || IsText(element));
        ended.First(element => string.Equals(element.AutomationId, header.AutomationId, StringComparison.Ordinal)).Invoke();
        IReadOnlyList<Element> unfolded = await app.UntilAsync(static shown => shown.Any(IsText), "the whole reasoning", Ct);
        Element text = unfolded.First(IsText);
        Assert.True(Height(text) > 8 * pitch, $"The whole reasoning stood {Height(text)} px tall.");
        Assert.DoesNotContain(unfolded, element => element.ControlType == UIA_CONTROLTYPE_ID.UIA_ScrollBarControlTypeId && Overlaps(element, text));
    }

    /// <summary>
    /// Streams the reasoning in pieces of a few words, each ending in a word of its own, and reads the window as laid out after each; it goes
    /// on well past six lines, so the lines move up many times and the window drops the laid-out lines above it. Two lines are kept.
    /// </summary>
    private static async Task<List<double>> GrowAsync(ScriptedHost host, DesktopApp app, BoardScene scene, TurnId turn)
    {
        var heights = new List<double>();
        bool shortKept = false;
        int full = 0;
        for (int piece = 0; piece < 120 && full < 24; piece++)
        {
            string mark = "m" + piece.ToString(CultureInfo.InvariantCulture);
            string words = (piece == 0 ? "The owner asks for the solar system" : " " + Piece(piece)) + " " + mark;
            await host.SendAsync(UiMethods.TurnThinking, new TurnTextBody(scene.Tidy, turn, words));
            IReadOnlyList<Element> shown = await app.UntilAsync(shown => shown.Any(element => IsWindow(element) && element.Name.EndsWith(" " + mark, StringComparison.Ordinal)), "the window with piece " + mark, Ct);
            Element window = shown.First(IsWindow);
            Assert.DoesNotContain(shown, static element => element.AutomationId.EndsWith(".latest", StringComparison.Ordinal));
            Assert.DoesNotContain(shown, element => element.ControlType == UIA_CONTROLTYPE_ID.UIA_ScrollBarControlTypeId && Overlaps(element, window));
            double height = Height(window);
            heights.Add(height);

            // The first piece is shorter than a line: its height is one line, the pitch the others are counted in until the test measures it.
            int lines = Lines(height, heights[0]);
            if (lines == 2 && !shortKept)
            {
                Keep(app, "thinking-window-short");
                shortKept = true;
            }

            full = lines == 6 ? full + 1 : full;
        }

        return heights;
    }

    private static bool IsWindow(Element element) => element.AutomationId.StartsWith("conversation.thinking.", StringComparison.Ordinal) && element.AutomationId.EndsWith(".window", StringComparison.Ordinal);

    private static bool IsText(Element element) => element.AutomationId.StartsWith("conversation.thinking.", StringComparison.Ordinal) && element.AutomationId.EndsWith(".text", StringComparison.Ordinal);

    /// <summary>A piece of reasoning of a few words, about half a line of the column.</summary>
    private static string Piece(int at) => (at % 5) switch
    {
        0 => "then the planets with radial gradients",
        1 => "and their orbits drawn as thin ellipses",
        2 => "with Saturn's rings tilted a little",
        3 => "labels set in a small quiet type",
        _ => "and the asteroid belt as faint dots",
    };

    private static int Lines(double height, double pitch) => (int)Math.Round(height / pitch, MidpointRounding.AwayFromZero);

    private static double Height(Element element)
    {
        Windows.Win32.Foundation.RECT bounds = element.Native.CurrentBoundingRectangle;
        return bounds.bottom - bounds.top;
    }

    private static bool Overlaps(Element element, Element other)
    {
        Windows.Win32.Foundation.RECT one = element.Native.CurrentBoundingRectangle;
        Windows.Win32.Foundation.RECT two = other.Native.CurrentBoundingRectangle;
        return one.left < two.right && two.left < one.right && one.top < two.bottom && two.top < one.bottom;
    }

    private static void Keep(DesktopApp app, string name)
    {
        // The mark turns and the time counts, so the window never stands still: it is taken as it is.
        WindowCapture capture = WindowCapture.Of(app.Window.CurrentNativeWindowHandle);
        string directory = Path.Combine(RepositoryPaths.Root, "artifacts", "polish");
        Directory.CreateDirectory(directory);
        capture.Save(Path.Combine(directory, name + ".png"));
        Assert.True(capture.Colours > 16, $"The window drew {capture.Colours} colours.");
    }
}
