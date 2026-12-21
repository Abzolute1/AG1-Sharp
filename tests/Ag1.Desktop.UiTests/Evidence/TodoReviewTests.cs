using System.Globalization;
using System.Runtime.CompilerServices;
using System.Text.Json;
using Ag1.Contracts.Ipc;
using Ag1.Desktop.Presentation.Design;
using Ag1.Desktop.UiTests.Support;
using Ag1.Domain.Ids;
using Ag1.Domain.Primitives;
using Ag1.Testing;
using Windows.Win32;
using Windows.Win32.Foundation;
using Windows.Win32.UI.Accessibility;
using Windows.Win32.UI.WindowsAndMessaging;

namespace Ag1.Desktop.UiTests.Evidence;

/// <summary>
/// Pictures of the live to-do list joined to the message box for the owner's review (2026-12-10), in the dark and the light theme, against
/// a scripted Host whose <c>task.read</c> the test changes and announces as the journal would: four items open and closed, a long list
/// folded and with its done items opened, the list over the plan strip, a narrow window, and the session panel without its old Todo. On
/// the way it checks what a picture cannot: the conversation stays at its end, or at the reader's place, as the list opens and closes;
/// an update never takes the keyboard; the header is a control the keyboard reaches. Kept in <c>artifacts/todo-review</c>, which git
/// ignores. Nothing types or presses a key.
/// </summary>
[Collection(SerialTiming.Name)]
public sealed class TodoReviewTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static string Pictures => Path.Combine(RepositoryPaths.Root, "artifacts", "todo-review");

    [Theory]
    [InlineData(nameof(ThemeChoice.Graphite))]
    [InlineData(nameof(ThemeChoice.Light))]
    public async Task The_live_todo_list_over_the_message_box_drawn_for_the_owners_review(string theme)
    {
        string tone = string.Equals(theme, nameof(ThemeChoice.Light), StringComparison.Ordinal) ? "light" : "dark";
        var scene = new BoardScene(TimeProvider.System.GetUtcNow());
        var shown = new StrongBox<TaskBody>(Four());
        await using ScriptedHost host = ScriptedHost.Start(scripted =>
        {
            scene.Serve(scripted);
            // A turn that stopped with items open: the list stays where the work stopped, and nothing on screen moves by itself.
            scripted.Answer(UiMethods.SessionList, new SessionListBody([.. scene.Sessions().Select(session => session.SessionId == scene.Tidy ? session with { Run = SessionRunStates.Idle, Busy = false, AgentsRunning = 0 } : session)]))
                .Answer(UiMethods.ConversationRead, new ConversationBody(TranscriptShapes.Turns("owner", running: false), More: false))
                .Answer<TaskReadBody, TaskBody>(UiMethods.TaskRead, _ => Volatile.Read(ref shown.Value!));
        });
        string file = DisplayPreferences.FileIn(host.DataDirectory);
        Directory.CreateDirectory(Path.GetDirectoryName(file)!);
        await File.WriteAllTextAsync(file, "window=20,20,1800,1125,False\ntheme=" + theme + "\n", Ct);
        await using DesktopApp app = await Keyboard.LaunchAsync(host.DataDirectory, Ct);
        var run = new Run(app, host, scene, shown, tone, []);

        await OpenAndClosedAsync(run);
        await PlaceKeptAsync(run);
        await LongListAsync(run);
        await PlanNarrowAndPanelAsync(run);
        await File.WriteAllLinesAsync(Path.Combine(Pictures, $"measures-{tone}.txt"), run.Notes, Ct);
    }

    /// <summary>1 and 2: four items, one done, one in hand, two to come, open under the conversation's end with the panel closed; then closed.</summary>
    private static async Task OpenAndClosedAsync(Run run)
    {
        DesktopApp app = run.App;
        await SessionBoardTests.Shown(app, run.Host, async () =>
        {
            (await app.ElementAsync("sidebar.session." + TypedId.Format(run.Scene.Tidy), Ct)).Select();
            await app.UntilAsync(static visible => visible.Any(static element => string.Equals(element.Name, "In progress: Sort them by date", StringComparison.Ordinal)), "the item in hand", Ct);
        });
        // The session opens with "Jump to latest" showing in this scripted scene, with or without a list (as before this change): the
        // jump puts the reader back to following, which is where the measures below start.
        if (Element.Find(app.Uia, app.Window, "conversation.jump") is { } jump)
        {
            jump.Invoke();
            await app.UntilAsync(static visible => !visible.Any(static element => string.Equals(element.AutomationId, "conversation.jump", StringComparison.Ordinal)), "the conversation following", Ct);
        }

        IReadOnlyList<Element> open = Element.Visible(app.Uia, app.Window);
        Assert.DoesNotContain(open, static element => string.Equals(element.AutomationId, "details.pane", StringComparison.Ordinal));
        Assert.Equal(4, open.Count(static element => element.Name.StartsWith("Done: ", StringComparison.Ordinal) || element.Name.StartsWith("In progress: ", StringComparison.Ordinal) || element.Name.StartsWith("Not started: ", StringComparison.Ordinal)));
        Assert.Equal("1 of 4", open.Single(static element => string.Equals(element.AutomationId, "composer.todo.progress", StringComparison.Ordinal)).Name);
        Keep(app, $"01-expanded-four-{run.Tone}");

        // The conversation stays at its end as the list closes and opens.
        IUIAutomationScrollPattern scroll = await ScrollAsync(app);
        _ = await app.Uia.UntilAsync(() => scroll.CurrentVerticallyScrollable != 0 && scroll.CurrentVerticalScrollPercent > 99.5 ? app.Window : null, TimeSpan.FromSeconds(30), "the conversation at its end", Ct);
        Element toggle = await app.ElementAsync("composer.todo.toggle", Ct);
        Assert.True(toggle.Focusable, "The list's header is not a control the keyboard reaches.");
        Assert.Equal("Hide the to-do items", toggle.Name);
        Assert.Null(Element.Find(app.Uia, app.Window, "conversation.jump"));
        toggle.Invoke();
        await app.UntilAsync(static visible => !visible.Any(static element => string.Equals(element.AutomationId, "composer.todo.list", StringComparison.Ordinal)), "the list closed", Ct);
        Still(app);
        run.Notes.Add(string.Create(CultureInfo.InvariantCulture, $"closed at the end: {scroll.CurrentVerticalScrollPercent:0.0}% of the conversation, jump shown {Element.Find(app.Uia, app.Window, "conversation.jump") is not null}"));
        Assert.True(scroll.CurrentVerticalScrollPercent > 99.5, "The conversation left its end as the list closed: " + run.Notes[^1]);

        // Closed: one line with the progress and the item in hand; the keyboard on its header.
        (await app.ElementAsync("composer.todo.toggle", Ct)).Focus();
        Keep(app, $"02-collapsed-{run.Tone}");
        Assert.Equal("Show the to-do items", (await app.ElementAsync("composer.todo.toggle", Ct)).Name);
        (await app.ElementAsync("composer.todo.toggle", Ct)).Invoke();
        await app.ElementAsync("composer.todo.list", Ct);
        Still(app);
        run.Notes.Add(string.Create(CultureInfo.InvariantCulture, $"opened at the end: {scroll.CurrentVerticalScrollPercent:0.0}%, jump shown {Element.Find(app.Uia, app.Window, "conversation.jump") is not null}"));
        Assert.True(scroll.CurrentVerticalScrollPercent > 99.5, "The conversation left its end as the list opened: " + run.Notes[^1]);
    }

    /// <summary>A reader scrolled up keeps their place as the list closes; then back to the end.</summary>
    private static async Task PlaceKeptAsync(Run run)
    {
        DesktopApp app = run.App;
        IUIAutomationScrollPattern scroll = await ScrollAsync(app);
        scroll.SetScrollPercent(-1, 30);
        // Where it comes to rest depends on how much of the conversation is drawn; it is enough that the reader has left the end.
        await app.ElementAsync("conversation.jump", Ct);
        Still(app);
        (string Id, int Top) before = FirstInView(app) ?? throw new InvalidOperationException("Nothing of the conversation is in view.");
        (await app.ElementAsync("composer.todo.toggle", Ct)).Invoke();
        await app.UntilAsync(static visible => !visible.Any(static element => string.Equals(element.AutomationId, "composer.todo.list", StringComparison.Ordinal)), "the list closed while reading", Ct);
        Still(app);
        (string Id, int Top) after = FirstInView(app) ?? throw new InvalidOperationException("Nothing of the conversation is in view.");
        run.Notes.Add($"reading: {before.Id} at {before.Top} px, then {after.Id} at {after.Top} px");
        Assert.True(string.Equals(before.Id, after.Id, StringComparison.Ordinal) && Math.Abs(before.Top - after.Top) <= 1, "The reader's place moved as the list closed: " + run.Notes[^1]);
        (await app.ElementAsync("composer.todo.toggle", Ct)).Invoke();
        await app.ElementAsync("composer.todo.list", Ct);
        (await app.ElementAsync("conversation.jump", Ct)).Invoke();
    }

    /// <summary>
    /// 3 and 4: twenty items, twelve done: the done ones in one line, the item in hand and four to come, the last three in one line; then the
    /// done line opened. The update arrives as the journal says the list changed, while the keyboard is in the message box; it stays there.
    /// </summary>
    private static async Task LongListAsync(Run run)
    {
        DesktopApp app = run.App;
        Element input = await app.ElementAsync("composer.input", Ct);
        input.Focus();
        try
        {
            await app.Uia.UntilAsync(() => WithinInput(app, input) ? input : null, TimeSpan.FromSeconds(15), "keyboard focus in the message box before the update", Ct);
        }
        catch (TimeoutException error)
        {
            IUIAutomationElement? focused = app.Uia.Automation.GetFocusedElement();
            bool active = UiNative.GetForegroundWindow() == app.Window.CurrentNativeWindowHandle;
            bool own = focused?.CurrentProcessId == app.Window.CurrentProcessId;
            bool edit = input.HasKeyboardFocus;
            bool shown = !input.Native.CurrentIsOffscreen;
            throw new TimeoutException($"Focus test active {active}, owner {own}, edit {edit}, visible {shown}.", error);
        }
        Still(app);
        Assert.True(WithinInput(app, input), "The message box lost focus before the update.");
        string before = Focused(app);
        Volatile.Write(ref run.Shown.Value, Twenty());
        await TodoChangedAsync(run, 1);
        await app.ElementAsync("composer.todo.done", Ct);
        Still(app);
        run.Notes.Add($"keyboard: {before}, after the update {Focused(app)}");
        Assert.True(WithinInput(app, input), "The update took the keyboard from the message box: " + run.Notes[^1]);
        IReadOnlyList<Element> folded = Element.Visible(app.Uia, app.Window);
        Assert.Equal("Show the 12 done items", folded.Single(static element => string.Equals(element.AutomationId, "composer.todo.done", StringComparison.Ordinal)).Name);
        Assert.Equal("Show 3 more items", folded.Single(static element => string.Equals(element.AutomationId, "composer.todo.more", StringComparison.Ordinal)).Name);
        Assert.Contains(folded, static element => string.Equals(element.Name, "In progress: Write the summary", StringComparison.Ordinal));
        Keep(app, $"03-long-list-folded-{run.Tone}");

        (await app.ElementAsync("composer.todo.done", Ct)).Invoke();
        await app.UntilAsync(static visible => visible.Any(static element => string.Equals(element.AutomationId, "composer.todo.done", StringComparison.Ordinal) && element.Name.StartsWith("Hide", StringComparison.Ordinal)), "the done items opened", Ct);
        Keep(app, $"04-long-list-done-opened-{run.Tone}");
        (await app.ElementAsync("composer.todo.done", Ct)).Invoke();
    }

    /// <summary>
    /// 5 to 7: the four items over the plan strip, the plan's actions next to the input and neither hiding the other's; a narrow window; and
    /// the session panel, opened on purpose, with no Todo of its own any more.
    /// </summary>
    private static async Task PlanNarrowAndPanelAsync(Run run)
    {
        DesktopApp app = run.App;
        Volatile.Write(ref run.Shown.Value, Four());
        await TodoChangedAsync(run, 2);
        await app.UntilAsync(static visible => !visible.Any(static element => string.Equals(element.AutomationId, "composer.todo.done", StringComparison.Ordinal)), "the four items again", Ct);
        await run.Host.SendAsync(UiMethods.ApprovalRequested, BoardScene.Question(run.Scene.Tidy, TimeProvider.System.GetUtcNow()) with { Tool = "plan", Reasons = [Ag1.Domain.Policy.AskReason.PlanAcceptance] });
        await app.ElementAsync("composer.plan.review", Ct);
        Apart(app, run.Notes);
        Keep(app, $"05-with-plan-strip-{run.Tone}");

        HWND window = app.Window.CurrentNativeWindowHandle;
        Assert.True(UiNative.SetWindowPos(window, HWND.Null, 0, 0, 1000, 820, SET_WINDOW_POS_FLAGS.SWP_NOMOVE | SET_WINDOW_POS_FLAGS.SWP_NOZORDER | SET_WINDOW_POS_FLAGS.SWP_NOSENDCHANGING));
        await app.UntilAsync(visible => visible.Any(static element => string.Equals(element.AutomationId, "composer.todo", StringComparison.Ordinal)) && Bounds(app).right - Bounds(app).left <= 1010, "the narrow window", Ct);
        Apart(app, run.Notes);
        Keep(app, $"06-narrow-window-{run.Tone}");
        Assert.True(UiNative.SetWindowPos(window, HWND.Null, 0, 0, 1800, 1125, SET_WINDOW_POS_FLAGS.SWP_NOMOVE | SET_WINDOW_POS_FLAGS.SWP_NOZORDER | SET_WINDOW_POS_FLAGS.SWP_NOSENDCHANGING));

        await SessionBoardTests.OpenPanelAsync(app);
        IReadOnlyList<Element> panel = await app.UntilAsync(static visible => visible.Any(static element => string.Equals(element.AutomationId, "details.workers", StringComparison.Ordinal)), "the panel", Ct);
        Assert.DoesNotContain(panel, static element => string.Equals(element.AutomationId, "details.todo", StringComparison.Ordinal));
        Keep(app, $"07-session-panel-without-todo-{run.Tone}");
    }

    private static async Task<IUIAutomationScrollPattern> ScrollAsync(DesktopApp app) =>
        (IUIAutomationScrollPattern)(await app.ElementAsync("conversation.scroll", Ct)).Native.GetCurrentPattern(UIA_PATTERN_ID.UIA_ScrollPatternId);

    /// <summary>The list of four: one done, one in hand, two to come.</summary>
    private static TaskBody Four() => new(
        [new TaskTodoBody("Read the notes", "done"), new TaskTodoBody("Sort them by date", "inProgress"), new TaskTodoBody("Put a five-line summary on top", "open"), new TaskTodoBody("Run the tests", "open")],
        []);

    /// <summary>A long run's list: twelve done, one dropped, one in hand, seven to come.</summary>
    private static TaskBody Twenty() => new(
        [
            new("Read the notes", "done"), new("List the dated headings", "done"), new("Find the undated notes", "done"), new("Check the tree for other changes", "done"),
            new("Sort the November notes", "done"), new("Sort the October notes", "done"), new("Merge the two files", "done"), new("Fix the heading levels", "done"),
            new("Ask about the plumber's note", "cancelled"), new("Move the undated notes to the end", "done"), new("Spell-check the notes", "done"),
            new("Normalise the dates", "done"), new("Remove the duplicate notes", "done"), new("Write the summary", "inProgress"),
            new("Put the summary on top", "open"), new("Run the tests", "open"), new("Fix what the tests find", "open"), new("Update the changelog", "open"),
            new("Check the links in the notes", "open"), new("Re-read the whole file", "open"), new("Say what changed", "open"),
        ],
        []);

    /// <summary>Says the session's list changed, as the Host's journal does after a <c>todo</c> call.</summary>
    private static async Task TodoChangedAsync(Run run, int number)
    {
        using JsonDocument payload = JsonDocument.Parse("{}");
        await run.Host.SendAsync(UiMethods.JournalEvent, new JournalEventBody(200 + number, StreamId.ForSession(run.Scene.Tidy).ToString(), 50 + number, "todo.updated", 1, TimeProvider.System.GetUtcNow(), payload.RootElement.Clone()));
    }

    /// <summary>The list's header, the plan's two actions and the input are each drawn whole, top to bottom in that order, none over another.</summary>
    private static void Apart(DesktopApp app, List<string> notes)
    {
        IReadOnlyList<Element> visible = Element.Visible(app.Uia, app.Window);
        RECT Of(string id) => visible.Single(element => string.Equals(element.AutomationId, id, StringComparison.Ordinal)).Native.CurrentBoundingRectangle;
        RECT header = Of("composer.todo.toggle");
        RECT plan = Of("composer.plan");
        RECT review = Of("composer.plan.review");
        RECT back = Of("composer.plan.send-back");
        RECT input = Of("composer.input");
        notes.Add($"stack: list header {header.top}-{header.bottom}, plan strip {plan.top}-{plan.bottom}, input {input.top}-{input.bottom}");
        Assert.True(header.bottom <= plan.top && plan.bottom <= input.top, "The list, the plan strip and the input are not stacked in that order: " + notes[^1]);
        Assert.True(review.top >= plan.top && review.bottom <= plan.bottom && back.top >= plan.top && back.bottom <= plan.bottom, "The plan's actions are not drawn whole inside its strip.");
        Assert.True(review.right <= plan.right && back.left >= plan.left, "The plan's actions run past its strip.");
    }

    private static RECT Bounds(DesktopApp app) => app.Window.CurrentBoundingRectangle;

    private static bool WithinInput(DesktopApp app, Element input)
    {
        IUIAutomationElement focused = app.Uia.Automation.GetFocusedElement();
        RECT at = focused.CurrentBoundingRectangle, box = input.Native.CurrentBoundingRectangle;
        return focused.CurrentProcessId == app.Window.CurrentProcessId && at.right > at.left && at.bottom > at.top
            && at.left >= box.left && at.right <= box.right && at.top >= box.top && at.bottom <= box.bottom;
    }

    /// <summary>The element the keyboard is on: its automation id, its control type and its rectangle, for the measures.</summary>
    private static string Focused(DesktopApp app)
    {
        IUIAutomationElement focused = app.Uia.Automation.GetFocusedElement();
        RECT at = focused.CurrentBoundingRectangle;
        return string.Create(CultureInfo.InvariantCulture, $"{focused.CurrentAutomationId} ({focused.CurrentControlType}) at {at.left},{at.top}-{at.right},{at.bottom}");
    }

    /// <summary>Waits for the window to draw the same picture twice, so that a measure is taken after the layout.</summary>
    private static void Still(DesktopApp app) => _ = WindowCapture.Settled(app.Window.CurrentNativeWindowHandle, TimeSpan.FromMilliseconds(400));

    /// <summary>The first prompt or answer in the conversation's view, and the top of its rectangle on the screen; null with none.</summary>
    private static (string Id, int Top)? FirstInView(DesktopApp app)
    {
        IReadOnlyList<Element> visible = Element.Visible(app.Uia, app.Window);
        Element? view = visible.FirstOrDefault(static element => string.Equals(element.AutomationId, "conversation.scroll", StringComparison.Ordinal));
        if (view is null)
        {
            return null;
        }

        RECT bounds = view.Native.CurrentBoundingRectangle;
        return visible
            .Where(static element => element.AutomationId.StartsWith("conversation.prompt.", StringComparison.Ordinal) || element.AutomationId.StartsWith("conversation.answer.", StringComparison.Ordinal))
            .Select(static element => (element.AutomationId, Rect: element.Native.CurrentBoundingRectangle))
            .Where(item => item.Rect.bottom > bounds.top && item.Rect.top < bounds.bottom)
            .OrderBy(static item => item.Rect.top)
            .Select(static item => ((string, int)?)(item.AutomationId, item.Rect.top))
            .FirstOrDefault();
    }

    /// <summary>The whole window, as it draws itself, once still.</summary>
    private static void Keep(DesktopApp app, string name)
    {
        WindowCapture capture;
        try
        {
            capture = WindowCapture.Settled(app.Window.CurrentNativeWindowHandle, TimeSpan.FromMilliseconds(400));
        }
        catch (TimeoutException)
        {
            // A running turn's ring turns and its time counts: the window is taken as it is.
            capture = WindowCapture.Of(app.Window.CurrentNativeWindowHandle);
        }

        Directory.CreateDirectory(Pictures);
        capture.Save(Path.Combine(Pictures, name + ".png"));
        Assert.True(capture.Colours > 16, $"The window drew {capture.Colours} colours.");
    }

    /// <summary>One run of the review: the app, its Host and scene, the list the Host answers now, the theme's word and the measures kept.</summary>
    private sealed record Run(DesktopApp App, ScriptedHost Host, BoardScene Scene, StrongBox<TaskBody> Shown, string Tone, List<string> Notes);
}
