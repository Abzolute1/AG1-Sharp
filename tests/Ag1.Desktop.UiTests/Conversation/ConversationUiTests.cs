using System.Runtime.InteropServices;
using Ag1.Contracts.Ipc;
using Ag1.Desktop.Presentation.Design;
using Ag1.Desktop.UiTests.Support;
using Ag1.Testing.Models;
using Windows.Win32.UI.Accessibility;
using Windows.Win32.UI.Input.KeyboardAndMouse;

namespace Ag1.Desktop.UiTests.Conversation;

/// <summary>
/// The conversation under UI Automation against a real Host (P6.4 contract 3; plan revision 73, C13): a message typed in
/// the composer and sent with Enter shows the model's answer; Stop is offered while the turn runs and stops it through
/// the Host; earlier turns are read on request.
/// </summary>
[Collection(SerialTiming.Name)]
public sealed class ConversationUiTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task A_message_typed_and_sent_with_Enter_shows_the_models_answer_and_Shift_Enter_does_not_send()
    {
        await using DesktopHost host = await DesktopHost.StartAsync(Ct);
        string session = await host.CreateSessionAsync(DesktopHost.Script(ModelScript.Say("Hello from the model.")));
        await host.SelectTranscriptModelAsync(session);
        await using DesktopApp app = await Keyboard.LaunchAsync(host.Options.DataDirectory, Ct);
        (await app.ElementAsync("sidebar.session." + session, Ct)).Select();
        Element composer = await app.ElementAsync("composer.input", Ct);

        Type(composer, "Hello?");
        composer.Native.SetFocus();
        await FocusedAsync(app, "composer.input");
        Keyboard.Press(app, VIRTUAL_KEY.VK_RETURN, shift: true);
        await app.Uia.UntilAsync(() => Value(composer).Contains('\r', StringComparison.Ordinal) || Value(composer).Contains('\n', StringComparison.Ordinal) ? composer : null, TimeSpan.FromSeconds(30), "a new line in the composer", Ct);
        Type(composer, "Hello?");
        Keyboard.Press(app, VIRTUAL_KEY.VK_RETURN);

        // An answer can already be on screen while the Host is still completing the turn.
        IReadOnlyList<Element> shown = await app.UntilAsync(static visible =>
            visible.Any(static element => string.Equals(element.Name, "Hello from the model.", StringComparison.Ordinal)) &&
            visible.Any(static element => element.AutomationId is "composer.send") &&
            !visible.Any(static element => element.AutomationId is "composer.stop"), "the answer and the return of Send after the turn", Ct);
        Assert.Contains(shown, static element => string.Equals(element.Name, "Hello?", StringComparison.Ordinal) && element.AutomationId.StartsWith("conversation.prompt.trn_", StringComparison.Ordinal));
        Assert.Equal(string.Empty, Value(composer));
        Assert.NotNull(Element.Find(app.Uia, app.Window, "composer.send"));
    }

    [Fact]
    public async Task A_message_while_a_tool_runs_steers_the_next_round_and_Queue_still_waits_for_a_separate_turn()
    {
        const string words = "Can you give me a quick status update?";
        await using DesktopHost host = await OwnerApp.HostAsync(Ct);
        string session = await host.CreateSessionAsync(DesktopHost.Script(
            ModelScript.Call(("c1", "shell", """{"command":"Set-Content -LiteralPath ready.txt -Value ready; while (-not (Test-Path go.txt)) { Start-Sleep -Milliseconds 100 }"}""")),
            ModelScript.Say("The checks just finished.")));
        await host.SetModeAsync("autonomous");
        await host.SelectTranscriptModelAsync(session);
        await using DesktopApp app = await OwnerApp.LaunchAsync(host, Ct);
        (await app.ElementAsync("sidebar.session." + session, Ct)).Select();
        Element composer = await app.ElementAsync("composer.input", Ct);
        Type(composer, "Start the checks.");
        (await app.ElementAsync("composer.send", Ct)).Invoke();
        string root = host.WorkspaceOf(session);
        try
        {
            _ = await app.Uia.UntilAsync(() => File.Exists(Path.Combine(root, "ready.txt")) ? root : null, TimeSpan.FromSeconds(30), "the running tool", Ct);
            Type(composer, "A separate turn.");
            (await app.ElementAsync("composer.queue.add", Ct)).Invoke();
            (await app.ElementAsync("composer.queue.remove", Ct)).Invoke();
            Type(composer, words);
            await app.ElementAsync("composer.stop", Ct);
            (await app.ElementAsync("composer.send", Ct)).Invoke();
            Assert.Contains(words, (await app.ElementAsync("composer.update", Ct)).Name, StringComparison.Ordinal);
            Assert.Empty(Value(composer));
            await app.ElementAsync("composer.stop", Ct);
            Assert.Null(Element.Find(app.Uia, app.Window, "composer.queue.remove"));
            CaptureUpdate(app, "steering-waiting", busy: true);
        }
        finally
        {
            await File.WriteAllTextAsync(Path.Combine(root, "go.txt"), "go", Ct);
        }

        IReadOnlyList<Element> visible = await app.UntilAsync(static items =>
            items.Any(static e => string.Equals(e.Name, "The checks just finished.", StringComparison.Ordinal)) &&
            items.Any(static e => e.AutomationId.StartsWith("conversation.update.", StringComparison.Ordinal) && string.Equals(e.Name, words, StringComparison.Ordinal)) &&
            items.All(static e => e.AutomationId is not ("composer.stop" or "composer.update")), "the answer after the owner update", Ct);
        Assert.Single(visible, static e => e.AutomationId.StartsWith("conversation.prompt.", StringComparison.Ordinal) && string.Equals(e.Name, "Start the checks.", StringComparison.Ordinal));
        CaptureUpdate(app, "steering-received");
    }

    private static void CaptureUpdate(DesktopApp app, string name, bool busy = false)
    {
        // The active turn intentionally animates.
        WindowCapture capture = busy
            ? WindowCapture.Of(app.Window.CurrentNativeWindowHandle)
            : WindowCapture.Settled(app.Window.CurrentNativeWindowHandle, TimeSpan.FromMilliseconds(400));
        string directory = Path.Combine(Ag1.Testing.RepositoryPaths.Root, "artifacts", "polish");
        Directory.CreateDirectory(directory);
        capture.Save(Path.Combine(directory, name + ".png"));
    }

    [Fact]
    public async Task Stop_is_offered_while_the_turn_runs_and_stops_it_through_the_Host()
    {
        await using DesktopHost host = await DesktopHost.StartAsync(Ct);
        string session = await host.CreateSessionAsync(DesktopHost.Script(
            ModelScript.Call(("c1", "shell", """{"command":"Start-Sleep -Seconds 300"}""")),
            ModelScript.Say("Unused.")));
        await host.SetModeAsync("autonomous");
        await host.SelectTranscriptModelAsync(session);
        await using DesktopApp app = await DesktopApp.LaunchAsync(host.Options.DataDirectory, Ct);
        (await app.ElementAsync("sidebar.session." + session, Ct)).Select();
        Element composer = await app.ElementAsync("composer.input", Ct);
        Type(composer, "Wait a long time.");
        (await app.ElementAsync("composer.send", Ct)).Invoke();

        Element stop = await app.ElementAsync("composer.stop", Ct);
        Assert.Equal("Stop the turn", stop.Name);
        Assert.Null(Element.Find(app.Uia, app.Window, "composer.send"));
        stop.Invoke();

        await app.ElementAsync("composer.send", Ct);
        await app.UntilAsync(static visible => visible.Any(static element => string.Equals(element.Name, "Stopped.", StringComparison.Ordinal)), "the turn's outcome", Ct);
        Assert.Null(Element.Find(app.Uia, app.Window, "composer.stop"));
    }

    [Fact]
    public async Task An_answers_Markdown_is_shown_as_text_with_lists_and_code_and_the_code_can_be_copied()
    {
        await using DesktopHost host = await DesktopHost.StartAsync(Ct);
        const string Answer = "You can:\n\n- **Edit** files\n- Run *commands*\n\n```powershell\nGet-ChildItem -File\n```";
        string session = await host.CreateSessionAsync(DesktopHost.Script(ModelScript.Say(Answer)));
        await host.PromptAsync(session, "What can you do?");
        await using DesktopApp app = await DesktopApp.LaunchAsync(host.Options.DataDirectory, Ct);
        (await app.ElementAsync("sidebar.session." + session, Ct)).Select();

        // The text between code blocks is one passage, so its name holds every line of it, without Markdown's marks.
        IReadOnlyList<Element> shown = await app.UntilAsync(static visible => visible.Any(static element => string.Equals(element.Name, "You can:\nEdit files\nRun commands", StringComparison.Ordinal)), "the rendered passage", Ct);

        Assert.DoesNotContain(shown, static element => element.Name.Contains("**", StringComparison.Ordinal) || element.Name.Contains("```", StringComparison.Ordinal));
        Assert.Single(shown, static element => string.Equals(element.Name, "Copy this answer", StringComparison.Ordinal) && element.AutomationId.StartsWith("conversation.copy.trn_", StringComparison.Ordinal));
        Assert.Contains(shown, static element => string.Equals(element.Name, "powershell code: Get-ChildItem -File", StringComparison.Ordinal));
        Element copy = Assert.Single(shown, static element => string.Equals(element.Name, "Copy this code", StringComparison.Ordinal));
        Assert.EndsWith(".copy", copy.AutomationId, StringComparison.Ordinal);
        copy.Invoke();
        await app.UntilAsync(static visible => visible.Any(static element => string.Equals(element.Name, "Copied this code", StringComparison.Ordinal)), "the copy confirmed", Ct);
    }

    [Fact]
    public async Task New_session_starts_a_session_in_the_granted_workspace_and_opens_it_ready_to_type()
    {
        // A Host with no model a session could use: New session makes the session at once, as before the start (2026-12-12); with a
        // model it leads to the start instead, and the first send makes the chat (StartUiTests).
        await using DesktopHost host = await DesktopHost.StartAsync(Ct);
        WorkspaceInfoBody granted = await host.GrantAsync("fresh-folder");
        // Granting a folder and selecting it for new sessions are distinct actions.
        DisplayPreferences.Load(DisplayPreferences.FileIn(host.Options.DataDirectory)).NewSessionFolder = Ag1.Domain.Ids.TypedId.Format(granted.WorkspaceId);
        await using DesktopApp app = await Keyboard.LaunchAsync(host.Options.DataDirectory, Ct);

        // The button is offered once the Host is connected; until then it is disabled, as a person sees it.
        Element start = await app.Uia.UntilAsync(() => Element.Find(app.Uia, app.Window, "sidebar.new-session") is { Enabled: true } found ? found : null, TimeSpan.FromSeconds(30), "New session enabled", Ct);
        start.Invoke();

        // The title is a placeholder until the first message. The sidebar announces the folder.
        await app.UntilAsync(static visible =>
            visible.Any(static item => item.AutomationId is "session.title" && item.Name is "New session: the session's menu") &&
            visible.Any(static item => item.AutomationId.StartsWith("sidebar.session.ses_", StringComparison.Ordinal)
                && item.Name.StartsWith("New session, in fresh-folder,", StringComparison.Ordinal)), "a new session in the chosen folder", Ct);
        await app.Uia.UntilAsync(() => app.Uia.Automation.GetFocusedElement() is { } focused && string.Equals(Element.Of(focused).AutomationId, "composer.input", StringComparison.Ordinal) ? focused : null, TimeSpan.FromSeconds(30), "the composer focused", Ct);

        // The id is in the session record (v11, D5).
        (await app.ElementAsync("session.title", Ct)).Invoke();
        (await app.ElementAsync("session.record", Ct)).Invoke();
        Element id = await app.ElementAsync("session.id", Ct);
        Assert.StartsWith("ses_", id.Name, StringComparison.Ordinal);
        SessionInfoBody created = Assert.Single((await host.SessionsAsync()).Sessions);
        Assert.Equal(granted.WorkspaceId, created.WorkspaceId);
        Assert.Equal(Ag1.Domain.Ids.TypedId.Format(created.SessionId), id.Name);
    }

    [Fact]
    public async Task A_closed_session_offers_no_composer_and_says_why()
    {
        await using DesktopHost host = await DesktopHost.StartAsync(Ct);
        string session = await host.CreateSessionAsync();
        await host.CloseSessionAsync(session);
        await using DesktopApp app = await DesktopApp.LaunchAsync(host.Options.DataDirectory, Ct);

        (await app.ElementAsync("sidebar.session." + session, Ct)).Select();
        Element composer = await app.Uia.UntilAsync(() => Element.Find(app.Uia, app.Window, "composer.input") is { Enabled: false } found ? found : null, TimeSpan.FromSeconds(30), "the composer disabled", Ct);

        Assert.False(composer.Enabled);
        Assert.StartsWith("Closed", (await app.ElementAsync("session.state", Ct)).Name, StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_tool_call_says_what_it_did_and_opens_to_its_arguments_and_a_thought_opens_to_its_reasoning()
    {
        await using DesktopHost host = await DesktopHost.StartAsync(Ct);
        string session = await host.CreateSessionAsync(DesktopHost.Script(
            ModelScript.Call(("c1", "read", """{"path":"notes.txt"}""")),
            DesktopHost.ThinkingAnswer("The file is not there, so I say so plainly and suggest creating it, since the user asked to read notes that do not exist yet.", "There are no notes yet.")));
        await host.PromptAsync(session, "Read the notes.");
        await using DesktopApp app = await DesktopApp.LaunchAsync(host.Options.DataDirectory, Ct);
        (await app.ElementAsync("sidebar.session." + session, Ct)).Select();

        // C22: the ended turn's work is one closed line, its answer apart and in view; opening the line shows the steps.
        IReadOnlyList<Element> folded = await app.UntilAsync(static visible => visible.Any(static element => element.AutomationId.StartsWith("conversation.work.trn_", StringComparison.Ordinal)), "the work's line", Ct);
        Element work = folded.First(static element => element.AutomationId.StartsWith("conversation.work.trn_", StringComparison.Ordinal));
        Assert.StartsWith("A file could not be read", work.Name, StringComparison.Ordinal);
        Assert.Contains("notes.txt", work.Name, StringComparison.Ordinal);
        Assert.DoesNotContain("AG1-PTH-", work.Name, StringComparison.Ordinal);
        Assert.Contains("· 1 step", work.Name, StringComparison.Ordinal);
        Assert.DoesNotContain(folded, static element => element.AutomationId.StartsWith("conversation.call.trn_", StringComparison.Ordinal));
        Assert.Contains(folded, static element => string.Equals(element.Name, "There are no notes yet.", StringComparison.Ordinal));
        work.Invoke();

        IReadOnlyList<Element> shown = await app.UntilAsync(static visible => visible.Any(static element => element.AutomationId.StartsWith("conversation.call.trn_", StringComparison.Ordinal)), "the call's row", Ct);
        Element row = shown.First(static element => element.AutomationId.StartsWith("conversation.call.trn_", StringComparison.Ordinal));
        Assert.Equal("Read notes.txt. Failed", row.Name);
        Assert.DoesNotContain(shown, static element => element.Name.StartsWith("Tools:", StringComparison.Ordinal));
        row.Invoke();
        // Read calls show the requested path directly. Other parts of the window can also name the file.
        Assert.Equal("notes.txt", (await app.ElementAsync(row.AutomationId + ".detail", Ct)).Name);

        // The reasoning is the second step's: the first only called the tool.
        IReadOnlyList<Element> closed = await app.UntilAsync(static visible => visible.Any(static element => string.Equals(element.Name, "The model's thinking for answer 2", StringComparison.Ordinal)), "the thought", Ct);
        Element thought = closed.First(static element => string.Equals(element.Name, "The model's thinking for answer 2", StringComparison.Ordinal));
        Assert.DoesNotContain(closed, static element => string.Equals(element.Name, "The file is not there, so I say so plainly and suggest creating it, since the user asked to read notes that do not exist yet.", StringComparison.Ordinal));
        thought.Invoke();
        await app.UntilAsync(static visible => visible.Any(static element => string.Equals(element.Name, "The file is not there, so I say so plainly and suggest creating it, since the user asked to read notes that do not exist yet.", StringComparison.Ordinal)), "the reasoning shown", Ct);
    }

    [Fact]
    public async Task A_turns_footer_says_the_servers_decode_rate_and_the_prompts_reading_apart()
    {
        // Plan revision 75, C18: test data in the figures of the owner's trial, through a real Host.
        await using DesktopHost host = await DesktopHost.StartAsync(Ct);
        string session = await host.CreateSessionAsync(DesktopHost.Script(
            [
                new Ag1.Contracts.Model.Timing(7_252, 18_530_290, 1, 0),
                new Ag1.Contracts.Model.TextDelta("Timed."),
                new Ag1.Contracts.Model.Timing(7_252, 18_530_290, 285, 6_336_020),
                new Ag1.Contracts.Model.Usage(Input: 7_256, Output: 285),
                new Ag1.Contracts.Model.Stop(Ag1.Contracts.Model.StopReason.EndTurn),
            ]));
        await host.PromptAsync(session, "How fast?");
        await using DesktopApp app = await DesktopApp.LaunchAsync(host.Options.DataDirectory, Ct);
        (await app.ElementAsync("sidebar.session." + session, Ct)).Select();

        // The window formats in the user's culture, so the figures are matched by their parts. The rate is the answer's Copy's
        // help text and tooltip, not a line under every answer (v11, D5).
        IReadOnlyList<Element> shown = await app.UntilAsync(static visible => visible.Any(IsRate), "the footer's rate", Ct);
        Assert.Matches(@"^285 tokens · 45[.,]0 tokens/s · read 7[,.   ]?252 tokens in 18[.,]5 s$", shown.First(IsRate).HelpText);
        Assert.DoesNotContain(shown, static element => element.Name.StartsWith("285 tokens", StringComparison.Ordinal) || element.Name.Contains("overall", StringComparison.Ordinal));

        static bool IsRate(Element element) => element.AutomationId.StartsWith("conversation.copy.", StringComparison.Ordinal) && element.HelpText.StartsWith("285 tokens · ", StringComparison.Ordinal);
    }

    [Fact]
    public async Task Earlier_turns_are_read_on_request()
    {
        await using DesktopHost host = await DesktopHost.StartAsync(Ct);
        int count = ConversationLimits.MaxTurns + 1;
        string session = await host.CreateSessionAsync(DesktopHost.Script([.. Enumerable.Range(1, count).Select(static index => ModelScript.Say($"Answer {index}."))]));
        for (int index = 1; index <= count; index++)
        {
            await host.PromptAsync(session, $"Question {index}.");
        }

        await using DesktopApp app = await DesktopApp.LaunchAsync(host.Options.DataDirectory, Ct);
        (await app.ElementAsync("sidebar.session." + session, Ct)).Select();
        // Wait for the initial jump to the newest turn. The offer can already be in the automation tree
        // while the virtualised transcript is still opening and following the end.
        var scroll = (IUIAutomationScrollPattern)(await app.ElementAsync("conversation.scroll", Ct)).Native.GetCurrentPattern(UIA_PATTERN_ID.UIA_ScrollPatternId);
        await app.Uia.UntilAsync(() => scroll.CurrentVerticallyScrollable != 0 && scroll.CurrentVerticalScrollPercent >= 99.9
            && InConversation(app, $"Answer {count}.") is { CurrentIsOffscreen: var hidden } && !hidden ? app.Window : null,
            TimeSpan.FromSeconds(30), "the newest answer at the end of the transcript", Ct);
        IUIAutomationElement offered = await app.Uia.UntilAsync(() => ById(app, "conversation.earlier"), TimeSpan.FromSeconds(30), "the offer of earlier turns", Ct);
        ((IUIAutomationScrollItemPattern)offered.GetCurrentPattern(UIA_PATTERN_ID.UIA_ScrollItemPatternId)).ScrollIntoView();
        Element earlier = await app.Uia.UntilAsync(() => Element.Find(app.Uia, app.Window, "conversation.earlier") is { Enabled: true } ready
            && InConversation(app, "Question 2.") is not null ? ready : null, TimeSpan.FromSeconds(30), "the offer beside the oldest loaded turn", Ct);
        // The session is titled by its first prompt (C34), so the check looks in the conversation, not the sidebar or the top bar.
        Assert.Null(InConversation(app, "Question 1."));
        Assert.NotNull(InConversation(app, "Question 2."));

        earlier.Invoke();

        await app.Uia.UntilAsync(() => InConversation(app, "Question 1."), TimeSpan.FromSeconds(30), "the earliest turn", Ct);
        await app.Uia.UntilAsync(() => Element.Find(app.Uia, app.Window, "conversation.earlier") is null ? app.Window : null, TimeSpan.FromSeconds(30), "no more earlier turns", Ct);
    }

    /// <summary>Puts <paramref name="text"/> in a text box through its value pattern.</summary>
    private static unsafe void Type(Element box, string text)
    {
        nint value = Marshal.StringToBSTR(text);
        try
        {
            ((IUIAutomationValuePattern)box.Native.GetCurrentPattern(UIA_PATTERN_ID.UIA_ValuePatternId)).SetValue(new Windows.Win32.Foundation.BSTR((char*)value));
        }
        finally
        {
            Marshal.FreeBSTR(value);
        }
    }

    private static string Value(Element box)
    {
        var pattern = (IUIAutomationValuePattern)box.Native.GetCurrentPattern(UIA_PATTERN_ID.UIA_ValuePatternId);
        return Element.Text(pattern.CurrentValue);
    }

    /// <summary>The element named <paramref name="name"/> inside the conversation, on screen or scrolled out of it.</summary>
    private static IUIAutomationElement? InConversation(DesktopApp app, string name) =>
        ById(app, "conversation.scroll")?.FindFirst(TreeScope.TreeScope_Descendants, app.Uia.Automation.CreatePropertyCondition(UIA_PROPERTY_ID.UIA_NamePropertyId, name));

    /// <summary>The element with <paramref name="automationId"/> anywhere in the window, on screen or scrolled out of it.</summary>
    private static IUIAutomationElement? ById(DesktopApp app, string automationId) =>
        app.Window.FindFirst(TreeScope.TreeScope_Descendants, app.Uia.Automation.CreatePropertyCondition(UIA_PROPERTY_ID.UIA_AutomationIdPropertyId, automationId));

    private static Task<IUIAutomationElement> FocusedAsync(DesktopApp app, string automationId) =>
        app.Uia.UntilAsync(() => app.Uia.Automation.GetFocusedElement() is { } focused && string.Equals(Element.Of(focused).AutomationId, automationId, StringComparison.Ordinal) ? focused : null, TimeSpan.FromSeconds(30), "focus on '" + automationId + "'", Ct);
}
