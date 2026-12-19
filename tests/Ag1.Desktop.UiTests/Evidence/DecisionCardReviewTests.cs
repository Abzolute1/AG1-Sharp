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
using Windows.Win32.UI.WindowsAndMessaging;

namespace Ag1.Desktop.UiTests.Evidence;

/// <summary>
/// Pictures of the decision card for the owner's review (2026-12-10), in the dark and the light theme, against a scripted Host whose
/// <c>conversation.read</c> the test changes and announces as the journal would: two replies, three, a long explanation and a long reply,
/// after a reply was chosen, beside the to-do list, with words already in the message box under it, and after the owner's own reply
/// answered it. On the way it checks what a picture cannot: the card never takes the keyboard from the message box; the message box stays
/// enabled and keeps what is typed; the buttons are controls the keyboard reaches; the card lies within the text column, over the message
/// box. Kept in <c>artifacts/decision-card</c>, which git ignores. Nothing presses a key or a button: every state is the Host's.
/// </summary>
[Collection(SerialTiming.Name)]
public sealed class DecisionCardReviewTests
{
    // What the extra request is asked for: what each reply leads to, in words of its own, not the answer again.
    private const string Explanation = "Install now restarts the service and drops two connections. Waiting keeps the crash until 2.1.";
    private const string Asking = "The update fixes the crash on start, but installing it restarts the service and drops the two open connections.\n\nInstall the update now?";
    private const string LongExplanation = "Tonight it ends by about midnight, once the long run is over and nobody reads usage. The weekend is as safe but keeps the old layout four more days, and its slow reports with it. No keeps the old table as it is, and the new usage views stay empty.";
    private const string LongAsking = "The migration rewrites every row of the usage table into the new layout. It takes about forty minutes on a journal this size, keeps the old table until it ends so nothing is lost, and needs 2 GB free on the data drive. The service stays up while it runs, but usage reads are slow.\n\nShall I run it tonight?";

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static string Pictures => Path.Combine(RepositoryPaths.Root, "artifacts", "decision-card");

    [Theory]
    [InlineData(nameof(ThemeChoice.Graphite))]
    [InlineData(nameof(ThemeChoice.Light))]
    public async Task The_decision_card_drawn_for_the_owners_review(string theme)
    {
        string tone = string.Equals(theme, nameof(ThemeChoice.Light), StringComparison.Ordinal) ? "light" : "dark";
        var scene = new BoardScene(TimeProvider.System.GetUtcNow());
        var read = new StrongBox<ConversationBody>(Read(Offer("Install the update now?", Explanation, ["Install now", "Wait for 2.1"])));
        var tasks = new StrongBox<TaskBody>(new TaskBody([], []));
        await using ScriptedHost host = ScriptedHost.Start(scripted =>
        {
            scene.Serve(scripted);
            scripted.Answer(UiMethods.SessionList, new SessionListBody([.. scene.Sessions().Select(session => session.SessionId == scene.Tidy ? session with { Run = SessionRunStates.Idle, Busy = false, AgentsRunning = 0 } : session)]))
                .Answer<ConversationReadBody, ConversationBody>(UiMethods.ConversationRead, _ => Volatile.Read(ref read.Value!))
                .Answer<TaskReadBody, TaskBody>(UiMethods.TaskRead, _ => Volatile.Read(ref tasks.Value!));
        });
        string file = DisplayPreferences.FileIn(host.DataDirectory);
        Directory.CreateDirectory(Path.GetDirectoryName(file)!);
        await File.WriteAllTextAsync(file, "window=20,20,1800,1125,False\ntheme=" + theme + "\n", Ct);
        await using DesktopApp app = await DesktopApp.LaunchAsync(host.DataDirectory, Ct);
        var run = new Run(app, host, scene, read, tasks, tone, []);

        await ChoicesAsync(run);
        await AnsweredAsync(run);
        Directory.CreateDirectory(Pictures);
        await File.WriteAllLinesAsync(Path.Combine(Pictures, $"measures-{tone}.txt"), run.Notes, Ct);
    }

    /// <summary>1 to 3: two replies, three, and the longest words an offer may have; the card never takes the keyboard.</summary>
    private static async Task ChoicesAsync(Run run)
    {
        DesktopApp app = run.App;
        await SessionBoardTests.Shown(app, run.Host, async () =>
        {
            (await app.ElementAsync("sidebar.session." + TypedId.Format(run.Scene.Tidy), Ct)).Select();
            await app.ElementAsync("conversation.offer." + TypedId.Format(Asked) + ".0", Ct);
        });
        if (Element.Find(app.Uia, app.Window, "conversation.jump") is { } jump)
        {
            jump.Invoke();
        }

        // The keyboard is in the message box when the card arrives, and stays there.
        (await app.ElementAsync("composer.input", Ct)).Focus();
        await run.ShowAsync(Read(Offer("Install the update now?", Explanation, ["Install now", "Wait for 2.1"]), first: "Is there an update for the service?"), "Reply: Install now");
        Still(app);
        Measure(run, "two replies");
        Assert.True((await app.ElementAsync("composer.input", Ct)).HasKeyboardFocus, "The card took the keyboard from the message box.");
        run.Notes.Add("placeholder as told to a screen reader: " + (await app.ElementAsync("composer.input", Ct)).HelpText);
        Keep(app, $"01-two-choices-{run.Tone}");

        // A model that copies the answer into the explanation anyway: the box is left out, and the card is its buttons alone.
        await run.ShowAsync(Read(Offer("Which build should I ship?", "The release build passed every test; the nightly adds the new parser but two of its tests are flaky.", ["Ship the release", "Ship the nightly", "Hold both"]), asking: "The release build passed every test; the nightly adds the new parser but two of its tests are flaky.\n\nWhich build should I ship?"), "Reply: Hold both");
        Still(app);
        Measure(run, "three replies");
        Keep(app, $"02-three-choices-{run.Tone}");

        // The longest explanation an offer may have, 280 characters, and replies of 38: wrapped, never cut.
        // A question put otherwise than the answer's last sentence shows under the box.
        await run.ShowAsync(Read(Offer("Run the migration of the usage table tonight, while nothing else runs?", LongExplanation, ["Yes, run it tonight after the long run", "Wait for the weekend, when it is quiet", "No"]), asking: LongAsking), "Reply: No");
        Still(app);
        Measure(run, "long words");
        Keep(app, $"03-long-explanation-and-label-{run.Tone}");

        // The same in a narrow window: the replies go onto lines of their own, each whole, within the column.
        HWND window = app.Window.CurrentNativeWindowHandle;
        Assert.True(UiNative.SetWindowPos(window, HWND.Null, 0, 0, 900, 820, SET_WINDOW_POS_FLAGS.SWP_NOMOVE | SET_WINDOW_POS_FLAGS.SWP_NOZORDER | SET_WINDOW_POS_FLAGS.SWP_NOSENDCHANGING));
        await app.UntilAsync(visible => app.Window.CurrentBoundingRectangle.right - app.Window.CurrentBoundingRectangle.left <= 910 && visible.Any(static element => string.Equals(element.Name, "Reply: No", StringComparison.Ordinal)), "the narrow window", Ct);
        Still(app);
        Measure(run, "narrow window");
        Keep(app, $"03b-long-labels-narrow-window-{run.Tone}");
        Assert.True(UiNative.SetWindowPos(window, HWND.Null, 0, 0, 1800, 1125, SET_WINDOW_POS_FLAGS.SWP_NOMOVE | SET_WINDOW_POS_FLAGS.SWP_NOZORDER | SET_WINDOW_POS_FLAGS.SWP_NOSENDCHANGING));
        await app.UntilAsync(_ => app.Window.CurrentBoundingRectangle.right - app.Window.CurrentBoundingRectangle.left > 1700, "the wide window", Ct);
        Still(app);
    }

    /// <summary>5, 6, 4 and 7: beside the to-do list, with words in the message box, after a reply was chosen, and after a reply of the owner's own.</summary>
    private static async Task AnsweredAsync(Run run)
    {
        DesktopApp app = run.App;

        Volatile.Write(ref run.Tasks.Value, new TaskBody([new TaskTodoBody("Read the notes", "done"), new TaskTodoBody("Sort them by date", "done"), new TaskTodoBody("Put a five-line summary on top", "inProgress"), new TaskTodoBody("Run the tests", "open")], []));
        await run.ShowAsync(Read(Offer("Install the update now?", Explanation, ["Install now", "Wait for 2.1"])), "Reply: Install now");
        await run.AnnounceAsync("todo.updated");
        await app.ElementAsync("composer.todo.toggle", Ct);
        Still(app);
        Measure(run, "beside the list");
        Keep(app, $"05-beside-the-todo-list-{run.Tone}");
        Volatile.Write(ref run.Tasks.Value, new TaskBody([], []));
        await run.AnnounceAsync("todo.updated");
        await app.UntilAsync(static visible => !visible.Any(static element => string.Equals(element.AutomationId, "composer.todo.toggle", StringComparison.Ordinal)), "the list gone", Ct);

        // Words already in the message box under the card: it stays enabled, keeps them, and keeps the keyboard.
        Element input = await app.ElementAsync("composer.input", Ct);
        input.Focus();
        input.SetValue("Install it tonight after the long run instead");
        Still(app);
        Assert.True(input.Native.CurrentIsEnabled != 0, "The message box is not enabled while the card shows.");
        Assert.Equal("Install it tonight after the long run instead", input.ValueText);
        Assert.True(input.HasKeyboardFocus, "The keyboard left the message box.");
        Assert.NotNull(Element.Find(app.Uia, app.Window, "conversation.offer." + TypedId.Format(Asked) + ".0"));
        Keep(app, $"06-text-typed-under-the-card-{run.Tone}");
        input.SetValue(string.Empty);

        // A press is the Host's to record: the card as the Host reads it after one, then after the owner's own words.
        await run.ShowAsync(Read(Offer("Install the update now?", Explanation, ["Install now", "Wait for 2.1"], OfferStates.Chosen, 1), reply: "Wait for 2.1", after: "Fine: I will leave it until 2.1 is out and check again then."), "Decision: Install the update now?");
        await app.UntilAsync(static visible => !visible.Any(static element => element.Name.StartsWith("Reply: ", StringComparison.Ordinal)), "no buttons", Ct);
        Still(app);
        Keep(app, $"04-after-a-choice-{run.Tone}");
        await run.ShowAsync(Read(Offer("Install the update now?", Explanation, ["Install now", "Wait for 2.1"], OfferStates.Replied), reply: "Install it tonight after the long run instead", after: "I will install it at 23:30, once the long run has finished, and tell you when the service is back."), "Decision: Install the update now?");
        await app.UntilAsync(static visible => !visible.Any(static element => element.Name.StartsWith("Reply: ", StringComparison.Ordinal)), "no buttons", Ct);
        Still(app);
        Keep(app, $"07-after-a-typed-reply-{run.Tone}");
    }
    private static int _scenes;

    private static readonly TurnId Earlier = TurnId.Parse("trn_000000000000000000000000000000a1");
    private static readonly TurnId Asked = TurnId.Parse("trn_000000000000000000000000000000a2");
    private static readonly TurnId Answer = TurnId.Parse("trn_000000000000000000000000000000a3");

    private static ConversationOfferBody Offer(string question, string explanation, IReadOnlyList<string> choices, string state = OfferStates.Open, int? chosen = null) =>
        new(question, explanation, choices, state, chosen);

    /// <summary>The session's turns: an earlier one, the one that asks and carries the offer, and when answered the owner's reply.</summary>
    private static ConversationBody Read(ConversationOfferBody offer, string first = "Is there an update for the service?", string? reply = null, string? after = null, string asking = Asking)
    {
        // Every offer shown is one the harness would record: within its bounds.
        Assert.Null(Ag1.Contracts.Events.OfferLimits.Problem(new Ag1.Contracts.Events.OfferMade(Asked, offer.Question, offer.Explanation, offer.Choices)));
        ConversationTurnBody earlier = Turn(Earlier, 100, "Check the service's logs for the crash on start.", "The crash comes from the old TLS library: it fails on the first handshake after a restart. Version 2.0.4 of the service ships the fix.");
        // Each scene is the turn read again with a later end, as a Host would only give a turn that changed: so the desktop lays it out anew.
        ConversationTurnBody asked = Turn(Asked, 200, first, asking) with { Offer = offer, EndedSeq = 250 + Interlocked.Increment(ref _scenes) };
        return new ConversationBody(reply is null ? [earlier, asked] : [earlier, asked, Turn(Answer, 300, reply, after ?? "Done.") with { EndedSeq = 350 + _scenes }], More: false);
    }

    private static ConversationTurnBody Turn(TurnId turn, long seq, string prompt, string answer) => new(
        turn,
        seq,
        prompt,
        PromptTruncated: false,
        [BoardScene.Answer(1, answer)],
        Ag1.Contracts.Events.TurnOutcome.EndTurn,
        seq + 50,
        ElapsedMs: 12_000);

    /// <summary>
    /// The card's edges against the latest answer's and the message box's, and every button's: within the text column, over the message
    /// box, each button drawn whole and reached by the keyboard.
    /// </summary>
    private static void Measure(Run run, string what)
    {
        DesktopApp app = run.App;
        List<string> notes = run.Notes;
        IReadOnlyList<Element> visible = Element.Visible(app.Uia, app.Window);
        Element card = visible.Single(static element => element.AutomationId.StartsWith("conversation.offer.", StringComparison.Ordinal) && element.Name.StartsWith("Decision: ", StringComparison.Ordinal));
        Element[] buttons = [.. visible.Where(element => element.AutomationId.StartsWith(card.AutomationId + ".", StringComparison.Ordinal))];
        Element answer = visible.Last(static element => element.AutomationId.StartsWith("conversation.answer.", StringComparison.Ordinal));
        RECT box = card.Native.CurrentBoundingRectangle;
        RECT text = answer.Native.CurrentBoundingRectangle;
        RECT input = visible.Single(static element => string.Equals(element.AutomationId, "composer.input", StringComparison.Ordinal)).Native.CurrentBoundingRectangle;
        notes.Add(string.Create(CultureInfo.InvariantCulture, $"{what}: card {box.left}-{box.right} x {box.top}-{box.bottom}; answer {text.left}-{text.right}; input top {input.top}; buttons {string.Join(", ", buttons.Select(static button => Rect(button)))}"));
        // A card with its quiet box is as wide as the text column; one of buttons alone starts where the column does and stays within it.
        Assert.True(Math.Abs(box.left - text.left) <= 1 && box.right <= text.right + 1, "The card is not in the text column: " + notes[^1]);
        Assert.True(Math.Abs(box.right - text.right) <= 1 || box.bottom - box.top < 48, "The card with its box is not at the text column's width: " + notes[^1]);
        Assert.True(box.bottom <= input.top, "The card is not over the message box: " + notes[^1]);
        Assert.All(buttons, button =>
        {
            RECT at = button.Native.CurrentBoundingRectangle;
            Assert.True(button.Focusable, $"{button.Name} is not a control the keyboard reaches.");
            Assert.True(at.left >= box.left && at.right <= box.right && at.bottom <= box.bottom, $"{button.Name} is drawn past the card: " + notes[^1]);
        });
    }

    private static string Rect(Element element)
    {
        RECT at = element.Native.CurrentBoundingRectangle;
        return string.Create(CultureInfo.InvariantCulture, $"'{element.Name}' {at.left}-{at.right} x {at.top}-{at.bottom}");
    }

    /// <summary>Waits for the window to draw the same picture twice, so that a measure is taken after the layout.</summary>
    private static void Still(DesktopApp app) => _ = WindowCapture.Settled(app.Window.CurrentNativeWindowHandle, TimeSpan.FromMilliseconds(400));

    /// <summary>The whole window, as it draws itself, once still.</summary>
    private static void Keep(DesktopApp app, string name)
    {
        WindowCapture capture = WindowCapture.Settled(app.Window.CurrentNativeWindowHandle, TimeSpan.FromMilliseconds(400));
        Directory.CreateDirectory(Pictures);
        capture.Save(Path.Combine(Pictures, name + ".png"));
        Assert.True(capture.Colours > 16, $"The window drew {capture.Colours} colours.");
    }

    /// <summary>One run of the review: the app, its Host and scene, what the Host answers now, the theme's word and the measures kept.</summary>
    private sealed record Run(DesktopApp App, ScriptedHost Host, BoardScene Scene, StrongBox<ConversationBody> Read, StrongBox<TaskBody> Tasks, string Tone, List<string> Notes)
    {
        private int _announced;

        /// <summary>Has the Host answer <paramref name="next"/> and say a turn ended, as its journal would; waits for <paramref name="until"/> to show.</summary>
        public async Task ShowAsync(ConversationBody next, string until)
        {
            Volatile.Write(ref Read.Value, next);
            await AnnounceAsync("turn.ended");
            await App.UntilAsync(visible => visible.Any(element => string.Equals(element.Name, until, StringComparison.Ordinal)), until, Ct);
        }

        /// <summary>Says an event of <paramref name="type"/> was written to the session's stream.</summary>
        public async Task AnnounceAsync(string type)
        {
            int number = ++_announced;
            using JsonDocument payload = JsonDocument.Parse("{}");
            await Host.SendAsync(UiMethods.JournalEvent, new JournalEventBody(400 + number, StreamId.ForSession(Scene.Tidy).ToString(), 80 + number, type, 1, TimeProvider.System.GetUtcNow(), payload.RootElement.Clone()));
        }
    }
}
