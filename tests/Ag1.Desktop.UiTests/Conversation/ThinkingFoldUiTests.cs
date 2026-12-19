using Ag1.Contracts.Ipc;
using Ag1.Desktop.Presentation.Design;
using Ag1.Desktop.UiTests.Support;
using Ag1.Domain.Ids;
using Ag1.Domain.Ports;
using Ag1.Testing;
using Windows.Win32.UI.Accessibility;

namespace Ag1.Desktop.UiTests.Conversation;

/// <summary>
/// The model's thinking in the transcript (rows D-P8-117 and D-P8-123; the owner, 2026-12-05: "We can't have two thinks and two spinners.",
/// "the thinking reading window should be collapseable and uncollapsed, right now i have a narrow scrolling window." and "the thinking area
/// needs to consist of 4-5 whole lines with line 6 being faded and not scrolling"), in an unseen window against a scripted Host that
/// streams a turn's reasoning. While the model thinks, the reasoning's header is the one indicator and the running line under the turn is
/// gone, never both; the block is its header and the window of its newest lines, which stays six lines tall however long the reasoning
/// grows; the header (UI Automation's Invoke: no pointer moves) collapses it to one line of the latest words and brings the window back.
/// Once the model writes, the running line says so again and the reasoning is folded; unfolded by the header, its whole text stands at its
/// natural height, far taller than the old box, and the choice is kept in the desktop's preferences. The window is kept, folded and
/// unfolded, in <c>artifacts/polish</c>.
/// </summary>
[Collection(SerialTiming.Name)]
public sealed class ThinkingFoldUiTests
{
    private const string Live = "conversation.live.now";

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task While_the_model_thinks_one_place_says_so_and_the_thinking_folds_and_unfolds_at_its_natural_height()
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

        // The model thinks: the header says it, the running line is silent, and the window of the newest lines shows.
        await host.SendAsync(UiMethods.TurnThinking, new TurnTextBody(scene.Tidy, turn, "The owner asks for a detailed SVG of the solar system.\n\nI will draw the sun with a gradient glow"));
        IReadOnlyList<Element> thinking = await app.UntilAsync(static shown => shown.Any(static element => IsPart(element, ".window") && element.Name.EndsWith("the sun with a gradient glow", StringComparison.Ordinal)) && !shown.Any(static element => string.Equals(element.AutomationId, Live, StringComparison.Ordinal)), "the window of the thinking", Ct);
        Element header = thinking.First(static element => element.AutomationId.StartsWith("conversation.thinking.", StringComparison.Ordinal) && element.AutomationId.EndsWith(".live1", StringComparison.Ordinal));
        Assert.DoesNotContain(thinking, static element => IsPart(element, ".latest") || IsPart(element, ".text"));

        // Collapsed by its header: one line of the latest words; and back.
        header.Invoke();
        IReadOnlyList<Element> collapsed = await app.UntilAsync(static shown => shown.Any(static element => IsPart(element, ".latest")) && !shown.Any(static element => IsPart(element, ".window")), "the latest words alone", Ct);
        Assert.EndsWith("the sun with a gradient glow", collapsed.First(static element => IsPart(element, ".latest")).Name, StringComparison.Ordinal);
        header.Invoke();
        _ = await app.UntilAsync(static shown => shown.Any(static element => IsPart(element, ".window")) && !shown.Any(static element => IsPart(element, ".latest")), "the window again", Ct);

        // A long reasoning: the window stays six lines tall, no taller, its header in view, and one place says that the model thinks.
        string more = string.Concat(Enumerable.Repeat("\n\n" + TranscriptShapes.Words(90), 12)) + " the end of it";
        await host.SendAsync(UiMethods.TurnThinking, new TurnTextBody(scene.Tidy, turn, ", planets with radial gradients and orbits as ellipses." + more));
        IReadOnlyList<Element> longer = await app.UntilAsync(static shown => shown.Any(static element => IsPart(element, ".window") && element.Name.EndsWith(" the end of it", StringComparison.Ordinal)), "the window of a long reasoning", Ct);
        Assert.InRange(Height(longer.First(static element => IsPart(element, ".window"))), 60, 300);
        string id = header.AutomationId;
        Assert.Contains(longer, element => string.Equals(element.AutomationId, id, StringComparison.Ordinal));
        _ = await app.UntilAsync(shown => shown.Any(element => string.Equals(element.AutomationId, id, StringComparison.Ordinal)) != shown.Any(static element => string.Equals(element.AutomationId, Live, StringComparison.Ordinal) && string.Equals(element.Name, "Thinking", StringComparison.Ordinal)), "one place that says it", Ct);

        // The model writes its answer: the running line speaks again, and the reasoning is folded.
        await host.SendAsync(UiMethods.TurnText, new TurnTextBody(scene.Tidy, turn, "Here is the drawing."));
        IReadOnlyList<Element> writing = await app.UntilAsync(static shown => shown.Any(static element => string.Equals(element.AutomationId, Live, StringComparison.Ordinal) && string.Equals(element.Name, "Writing", StringComparison.Ordinal)), "the running line again", Ct);
        Assert.DoesNotContain(writing, static element => IsPart(element, ".latest") || IsPart(element, ".window") || IsPart(element, ".text"));
        Keep(app, "thinking-folded");

        // Unfolded by its header: the whole text in the transcript's flow, as tall as its words, the choice kept.
        Element transcript = await app.ElementAsync("conversation.scroll", Ct);
        var scroll = (IUIAutomationScrollPattern)transcript.Native.GetCurrentPattern(UIA_PATTERN_ID.UIA_ScrollPatternId);
        double before = Extent(transcript, scroll);
        writing.First(element => string.Equals(element.AutomationId, id, StringComparison.Ordinal)).Invoke();
        // UI Automation clips a text block's bounding rectangle to the viewport on a short display.
        // Measure the actual growth of the transcript too, and require both ends of the text.
        _ = await app.UntilAsync(shown => shown.Any(element => IsPart(element, ".text")
            && element.Name.StartsWith("The owner asks for a detailed SVG", StringComparison.Ordinal)
            && element.Name.EndsWith(" the end of it", StringComparison.Ordinal)
            && (Height(element) > 400 || (Height(element) > 0 && Extent(transcript, scroll) - before > 400))), "the unfolded thinking at its height", Ct);
        Assert.Contains("thinking.open=True", await File.ReadAllTextAsync(DisplayPreferences.FileIn(host.DataDirectory), Ct), StringComparison.Ordinal);
        Keep(app, "thinking-unfolded");
    }

    [Fact]
    public async Task The_title_menu_can_hide_and_restore_model_thinking_during_a_reply()
    {
        var scene = new BoardScene(TimeProvider.System.GetUtcNow());
        TurnId turn = TurnId.New(new UuidV7IdSource(TimeProvider.System));
        var open = new ConversationTurnBody(turn, 100, "Check the figures.", PromptTruncated: false, [], StartedUtc: TimeProvider.System.GetUtcNow());
        await using ScriptedHost host = ScriptedHost.Start(scripted =>
        {
            scene.Serve(scripted);
            scripted.Answer(UiMethods.ConversationRead, new ConversationBody([open], More: false));
        });
        await using DesktopApp app = await DesktopApp.LaunchAsync(host.DataDirectory, Ct);
        (await app.ElementAsync("sidebar.session." + TypedId.Format(scene.Tidy), Ct)).Select();
        await app.ElementAsync(Live, Ct);
        await host.SendAsync(UiMethods.TurnThinking, new TurnTextBody(scene.Tidy, turn, "A private test phrase."));
        await app.UntilAsync(static shown => shown.Any(static e => IsPart(e, ".window")), "model thinking", Ct);
        await ToggleAsync();
        await host.SendAsync(UiMethods.TurnThinking, new TurnTextBody(scene.Tidy, turn, " A second phrase."));
        await app.UntilAsync(static shown => shown.Any(static e => string.Equals(e.AutomationId, Live, StringComparison.Ordinal)
            && string.Equals(e.Name, "Thinking", StringComparison.Ordinal))
            && !shown.Any(static e => e.AutomationId.StartsWith("conversation.thinking.", StringComparison.Ordinal)
                || e.Name.Contains("phrase.", StringComparison.Ordinal)), "one status and no thinking text", Ct);
        Keep(app, "thinking-hidden");
        await ToggleAsync();
        await app.UntilAsync(static shown => shown.Any(static e => IsPart(e, ".window")
            && e.Name.Contains("A private test phrase. A second phrase.", StringComparison.Ordinal)), "restored thinking", Ct);

        async Task ToggleAsync()
        {
            (await app.ElementAsync("session.title", Ct)).Invoke();
            Element choice = await app.ElementAsync("session.thinking", Ct);
            ((IUIAutomationTogglePattern)choice.Native.GetCurrentPattern(UIA_PATTERN_ID.UIA_TogglePatternId)).Toggle();
        }
    }

    private static bool IsPart(Element element, string part) => element.AutomationId.StartsWith("conversation.thinking.", StringComparison.Ordinal) && element.AutomationId.EndsWith(part, StringComparison.Ordinal);

    private static double Extent(Element transcript, IUIAutomationScrollPattern scroll) =>
        scroll.CurrentVerticalViewSize is > 0 and var percent ? 100 * Height(transcript) / percent : 0;

    private static double Height(Element element)
    {
        Windows.Win32.Foundation.RECT bounds = element.Native.CurrentBoundingRectangle;
        return bounds.bottom - bounds.top;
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
