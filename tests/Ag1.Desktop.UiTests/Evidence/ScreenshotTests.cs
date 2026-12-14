using Ag1.Desktop.Presentation.Design;
using Ag1.Desktop.UiTests.Support;
using Ag1.Testing;
using Ag1.Testing.Manifest;
using Windows.Win32;
using Windows.Win32.Foundation;
using Windows.Win32.UI.Accessibility;
using Windows.Win32.UI.WindowsAndMessaging;

namespace Ag1.Desktop.UiTests.Evidence;

/// <summary>
/// The visual evidence of each slice (the owner's checkpoint report; plan revision 70, C5 and C9): the app is launched
/// against a real offline Host in each theme and state, the window is captured as it draws itself once it is still, and
/// the capture is
/// kept in <c>artifacts/ui/P6</c>. Each capture is also checked: the window drew content, and, unless a contrast theme
/// is on, its background and sidebar are the chosen theme's exact tokens.
/// </summary>
[Collection(SerialTiming.Name)]
public sealed class ScreenshotTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public static TheoryData<string> Themes => [nameof(ThemeChoice.Graphite), nameof(ThemeChoice.Tokyo), nameof(ThemeChoice.Light)];

    [Theory]
    [MemberData(nameof(Themes))]
    public async Task Each_theme_draws_the_sessions_and_a_selected_session_in_its_own_tokens(string theme)
    {
        ThemeTokens tokens = ThemeTokens.All.Single(candidate => string.Equals(candidate.Name, theme, StringComparison.Ordinal));
        await using DesktopHost host = await DesktopHost.StartAsync(Ct);
        string first = await host.CreateSessionAsync(DesktopHost.Script(DesktopHost.ThinkingAnswer("The notes list three items.", "The notes hold three items, all done."), DesktopHost.ThinkingAnswer(string.Empty, "Nothing is left to do.")));
        await host.PromptAsync(first, "What do the notes say?");
        await host.PromptAsync(first, "Anything left?");
        _ = await host.CreateSessionAsync();
        Choose(host.Options.DataDirectory, theme);
        await using DesktopApp app = await DesktopApp.LaunchAsync(host.Options.DataDirectory, Ct);

        (await app.ElementAsync("sidebar.session." + first, Ct)).Select();
        await app.ElementAsync("session.state", Ct);
        await app.UntilAsync(static visible => visible.Any(static element => string.Equals(element.Name, "Nothing is left to do.", StringComparison.Ordinal)), "the conversation", Ct);

        WindowCapture capture = Keep(app, "desktop-" + theme.ToLowerInvariant() + "-session");
        AssertDrawn(capture, tokens, sidebar: true);
    }

    [Fact]
    public async Task A_turns_work_is_drawn_folded_and_open_with_its_calls_in_their_levels()
    {
        // C22: a listing of the empty workspace and a search that found nothing (notices), and a read of a file that is not there.
        await using DesktopHost host = await DesktopHost.StartAsync(Ct);
        string session = await host.CreateSessionAsync(DesktopHost.Script(
            Ag1.Testing.Models.ModelScript.Call(("c1", "ls", "{}"), ("c2", "grep", """{"pattern":"absent-word"}"""), ("c3", "read", """{"path":"missing.txt"}""")),
            DesktopHost.ThinkingAnswer("The listing worked, the search found nothing and the file is missing.", "The workspace is empty, and there is no missing.txt.")));
        await host.PromptAsync(session, "Look around.");
        await using DesktopApp app = await DesktopApp.LaunchAsync(host.Options.DataDirectory, Ct);
        (await app.ElementAsync("sidebar.session." + session, Ct)).Select();

        IReadOnlyList<Element> shown = await app.UntilAsync(static visible => visible.Any(static element => element.AutomationId.StartsWith("conversation.work.trn_", StringComparison.Ordinal)), "the work's line", Ct);
        Assert.Contains("· 3 steps · 2 notices · 1 failed", shown.First(static element => element.AutomationId.StartsWith("conversation.work.trn_", StringComparison.Ordinal)).Name, StringComparison.Ordinal);
        AssertDrawn(Keep(app, "desktop-graphite-work-folded"), ThemeTokens.Graphite, sidebar: true);
        shown.First(static element => element.AutomationId.StartsWith("conversation.work.trn_", StringComparison.Ordinal)).Invoke();
        await app.UntilAsync(static visible => visible.Count(static element => element.AutomationId.StartsWith("conversation.call.trn_", StringComparison.Ordinal)) == 3, "the three calls", Ct);
        AssertDrawn(Keep(app, "desktop-graphite-work-open"), ThemeTokens.Graphite, sidebar: true);
    }

    [Fact]
    public async Task The_todo_list_shows_over_the_message_box_the_panel_never_opens_by_itself_and_ctrl_d_closes_it()
    {
        // C23 and C33: the model's todo list, through a real Host; since 2026-12-10 it is the live list joined to the message box, and
        // the session panel no longer has a Todo of its own.
        await using DesktopHost host = await DesktopHost.StartAsync(Ct);
        string session = await host.CreateSessionAsync(DesktopHost.Script(
            Ag1.Testing.Models.ModelScript.Call(("t1", "todo", """{"op":"add","text":"Read the notes."}"""), ("t2", "todo", """{"op":"add","text":"Write a summary."}"""), ("t3", "task_state", """{"op":"add","kind":"decision","statement":"Summarise in five lines.","reason":"Short is better."}""")),
            Ag1.Testing.Models.ModelScript.Say("Planned.")));
        await host.PromptAsync(session, "Plan it.");
        await using DesktopApp app = await DesktopApp.LaunchAsync(host.Options.DataDirectory, Ct);
        (await app.ElementAsync("sidebar.session." + session, Ct)).Select();

        IReadOnlyList<Element> shown = await app.UntilAsync(static visible => visible.Any(static element => string.Equals(element.Name, "Planned.", StringComparison.Ordinal)), "the conversation", Ct);
        Assert.DoesNotContain(shown, static element => string.Equals(element.AutomationId, "details.pane", StringComparison.Ordinal));
        await app.UntilAsync(static visible => visible.Any(static element => string.Equals(element.Name, "Not started: Write a summary.", StringComparison.Ordinal)), "the todo over the message box", Ct);
        await app.ElementAsync("composer.todo", Ct);
        (await app.ElementAsync("details.toggle", Ct)).Invoke();

        IReadOnlyList<Element> panel = await app.UntilAsync(static visible => visible.Any(static element => string.Equals(element.AutomationId, "details.environment", StringComparison.Ordinal)), "the panel", Ct);
        Assert.DoesNotContain(panel, static element => string.Equals(element.AutomationId, "details.todo", StringComparison.Ordinal));
        AssertDrawn(Keep(app, "desktop-graphite-details-task"), ThemeTokens.Graphite, sidebar: true);

        (await app.ElementAsync("composer.input", Ct)).Focus();
        Keyboard.Press(Windows.Win32.UI.Input.KeyboardAndMouse.VIRTUAL_KEY.VK_D, control: true);
        await app.UntilAsync(static visible => !visible.Any(static element => string.Equals(element.AutomationId, "details.pane", StringComparison.Ordinal)), "the pane closed", Ct);
    }

    [Fact]
    public async Task The_context_and_history_tabs_show_the_recorded_requests_and_events_and_are_drawn()
    {
        // C24: two turns of a real Host; the tabs read the session's stream when first opened.
        await using DesktopHost host = await DesktopHost.StartAsync(Ct);
        string session = await host.CreateSessionAsync(DesktopHost.Script(DesktopHost.ThinkingAnswer("Short.", "One."), DesktopHost.ThinkingAnswer(string.Empty, "Two.")));
        await host.PromptAsync(session, "First.");
        await host.PromptAsync(session, "Second.");
        await using DesktopApp app = await DesktopApp.LaunchAsync(host.Options.DataDirectory, Ct);
        (await app.ElementAsync("sidebar.session." + session, Ct)).Select();
        await app.UntilAsync(static visible => visible.Any(static element => string.Equals(element.Name, "Two.", StringComparison.Ordinal)), "the conversation", Ct);

        // The record is opened on purpose, from the session title's menu (C33).
        (await app.ElementAsync("session.title", Ct)).Invoke();
        (await app.ElementAsync("session.record", Ct)).Invoke();
        (await app.ElementAsync("details.tab.context", Ct)).Select();
        IReadOnlyList<Element> requests = await app.UntilAsync(static visible => visible.Count(static element => element.Name.StartsWith("Request trn_", StringComparison.Ordinal)) == 2, "two requests", Ct);
        Assert.All(requests.Where(static element => element.Name.StartsWith("Request trn_", StringComparison.Ordinal)), static element => Assert.Contains("tokens", element.Name, StringComparison.Ordinal));
        AssertDrawn(Keep(app, "desktop-graphite-details-context"), ThemeTokens.Graphite, sidebar: true);

        (await app.ElementAsync("details.tab.history", Ct)).Select();
        await app.UntilAsync(static visible => visible.Count(static element => element.Name.EndsWith(", Turn started. Open in Advanced", StringComparison.Ordinal)) == 2, "the history", Ct);
        AssertDrawn(Keep(app, "desktop-graphite-details-history"), ThemeTokens.Graphite, sidebar: true);
    }

    [Fact]
    public async Task The_episodes_tab_shows_an_episode_with_its_outcome_and_is_drawn()
    {
        // C25: an episode the model opened and closed, through a real Host.
        await using DesktopHost host = await DesktopHost.StartAsync(Ct);
        string session = await host.CreateSessionAsync(DesktopHost.Script(
            Ag1.Testing.Models.ModelScript.Call(("e1", "episode", """{"op":"open","title":"Fix the flaky cache test"}""")),
            Ag1.Testing.Models.ModelScript.Call(("e2", "episode", """{"op":"close","outcome":"partial"}""")),
            Ag1.Testing.Models.ModelScript.Say("Done.")));
        await host.PromptAsync(session, "Fix it.");
        await using DesktopApp app = await DesktopApp.LaunchAsync(host.Options.DataDirectory, Ct);
        (await app.ElementAsync("sidebar.session." + session, Ct)).Select();
        await app.UntilAsync(static visible => visible.Any(static element => string.Equals(element.Name, "Done.", StringComparison.Ordinal)), "the conversation", Ct);

        // The record is opened on purpose, from the session title's menu (C33).
        (await app.ElementAsync("session.title", Ct)).Invoke();
        (await app.ElementAsync("session.record", Ct)).Invoke();
        (await app.ElementAsync("details.tab.episodes", Ct)).Select();
        await app.UntilAsync(static visible => visible.Any(static element => element.Name.StartsWith("Episode partial. Fix the flaky cache test. no claims", StringComparison.Ordinal)), "the episode", Ct);
        AssertDrawn(Keep(app, "desktop-graphite-details-episodes"), ThemeTokens.Graphite, sidebar: true);
    }

    [Fact]
    public async Task The_change_card_a_plans_text_and_an_event_in_advanced_are_read_from_the_host_and_drawn()
    {
        // C26: a turn that wrote two files, then a plan-first goal whose plan the owner accepted, through a real Host.
        await using DesktopHost host = await DesktopHost.StartAsync(Ct);
        await host.ApproveEverythingAsync();
        string session = await host.CreateSessionAsync(DesktopHost.Script(
            Ag1.Testing.Models.ModelScript.Call(
                ("c1", "write", """{"path":"docs/notes.md","content":"# Notes\n\n- one\n- two\n","expectedSha256":"absent"}"""),
                ("c2", "write", """{"path":"src/tidy.ps1","content":"Get-ChildItem\n","expectedSha256":"absent"}""")),
            Ag1.Testing.Models.ModelScript.Say("Both files are written."),
            Ag1.Testing.Models.ModelScript.Call(("p1", "submit_plan", """{"title":"Tidy the notes","steps":["Read the notes.","Sort them by date.","Write the summary."],"risks":["A note is lost."],"verification":["Count the notes before and after."]}""")),
            Ag1.Testing.Models.ModelScript.Say("Planned.")));
        await host.PromptAsync(session, "Write the notes and the script.");
        await host.StartGoalAsync(session, "Tidy the notes", planFirst: true);
        await using DesktopApp app = await DesktopApp.LaunchAsync(host.Options.DataDirectory, Ct);
        (await app.ElementAsync("sidebar.session." + session, Ct)).Select();

        IReadOnlyList<Element> card = await app.UntilAsync(static visible => visible.Any(static element => element.AutomationId.StartsWith("conversation.changes.trn_", StringComparison.Ordinal)), "the change card", Ct);
        Assert.Equal("Changed 2 files · +5 −0", card.First(static element => element.AutomationId.StartsWith("conversation.changes.trn_", StringComparison.Ordinal)).Name);
        AssertDrawn(Keep(app, "desktop-graphite-changes"), ThemeTokens.Graphite, sidebar: true);

        // The record is opened on purpose, from the session title's menu (C33).
        (await app.ElementAsync("session.title", Ct)).Invoke();
        (await app.ElementAsync("session.record", Ct)).Invoke();
        (await app.ElementAsync("details.tab.plans", Ct)).Select();
        IReadOnlyList<Element> plans = await app.UntilAsync(static visible => visible.Any(static element => element.AutomationId.StartsWith("details.plan.pln_", StringComparison.Ordinal)), "the plan's row", Ct);
        plans.First(static element => element.AutomationId.StartsWith("details.plan.pln_", StringComparison.Ordinal)).Invoke();
        await app.UntilAsync(static visible => visible.Any(static element => string.Equals(element.Name, "3. Write the summary.", StringComparison.Ordinal)), "the plan's text", Ct);
        AssertDrawn(Keep(app, "desktop-graphite-details-plan"), ThemeTokens.Graphite, sidebar: true);

        (await app.ElementAsync("details.tab.history", Ct)).Select();
        IReadOnlyList<Element> history = await app.UntilAsync(static visible => visible.Any(static element => element.Name.EndsWith(", Turn started. Open in Advanced", StringComparison.Ordinal)), "the history", Ct);
        history.First(static element => element.Name.EndsWith(", Turn started. Open in Advanced", StringComparison.Ordinal)).Focus();
        Keyboard.Press(Windows.Win32.UI.Input.KeyboardAndMouse.VIRTUAL_KEY.VK_RETURN);
        await app.UntilAsync(static visible => visible.Any(static element => string.Equals(element.AutomationId, "details.advanced.type", StringComparison.Ordinal) && string.Equals(element.Name, "turn.started", StringComparison.Ordinal)), "the event in Advanced", Ct);

        // The payload is below the fold: the view is scrolled to its end, as a person would (C32).
        Element views = await app.ElementAsync("record.views", Ct);
        ScrollToEnd(views);
        await app.ElementAsync("details.advanced.payload", Ct);
        AssertDrawn(Keep(app, "desktop-graphite-details-advanced"), ThemeTokens.Graphite, sidebar: true);
    }

    [Fact]
    public async Task A_goal_in_review_is_shown_with_the_models_account_apart_and_an_unseen_window_cannot_decide_it()
    {
        // C29: a goal the model completed without a verifier waits for the owner's review. The app is unseen, so it is not an owner
        // (C27): the card shows the review and says why it cannot decide.
        await using DesktopHost host = await DesktopHost.StartAsync(Ct);
        string session = await host.CreateSessionAsync(DesktopHost.Script(
            Ag1.Testing.Models.ModelScript.Call(("c1", "complete", """{"summary":"Tidied the notes and removed duplicates.","evidence":[]}""")),
            Ag1.Testing.Models.ModelScript.Say("Waiting for your review.")));
        await host.StartGoalAsync(session, "Tidy the notes", planFirst: false);
        await using DesktopApp app = await DesktopApp.LaunchAsync(host.Options.DataDirectory, Ct);
        (await app.ElementAsync("sidebar.session." + session, Ct)).Select();

        (await app.ElementAsync("details.toggle", Ct)).Invoke();
        await app.ElementAsync("details.review", Ct);
        Assert.Equal("The model's own account, not verified", (await app.ElementAsync("details.review.summary", Ct)).Name);

        // The decision is below the fold: the view is scrolled to its end, as a person would (C32).
        Element views = await app.ElementAsync("details.views", Ct);
        ScrollToEnd(views);
        Assert.False((await app.ElementAsync("details.review.accept", Ct)).Enabled);
        await app.UntilAsync(static visible => visible.Any(static element => element.Name.StartsWith("This window is not an owner", StringComparison.Ordinal)), "why it cannot decide", Ct);
        AssertDrawn(Keep(app, "desktop-graphite-details-review"), ThemeTokens.Graphite, sidebar: true);
    }

    [Fact]
    public async Task The_workspaces_page_lists_the_hosts_workspaces_and_the_tiers_and_a_window_that_is_not_an_owner_changes_nothing()
    {
        // C30: the app is unseen, so it is not an owner (C27): it shows what the Host lists, and offers no change.
        await using DesktopHost host = await DesktopHost.StartAsync(Ct);
        await host.GrantAsync("notes");
        await using DesktopApp app = await DesktopApp.LaunchAsync(host.Options.DataDirectory, Ct);

        (await app.ElementAsync("sidebar.workspaces", Ct)).Invoke();
        await app.UntilAsync(static visible => visible.Any(static element => string.Equals(element.Name, "notes", StringComparison.Ordinal)), "the granted workspace", Ct);
        Assert.False((await app.ElementAsync("workspaces.grant", Ct)).Enabled);
        Assert.False(Element.Visible(app.Uia, app.Window).First(static element => element.AutomationId.StartsWith("workspaces.revoke.", StringComparison.Ordinal)).Enabled);
        AssertDrawn(Keep(app, "desktop-graphite-workspaces"), ThemeTokens.Graphite, sidebar: true);

        // The tier disclosure is below the fold: found anywhere in the window, then scrolled into view as a person would.
        // v11, stage D: the tiers are a topic of Folders and tools of their own.
        (await app.ElementAsync("settings.topic.tiers", Ct)).Invoke();
        Windows.Win32.UI.Accessibility.IUIAutomationElement tier = await app.Uia.UntilAsync(
            () => app.Window.FindFirst(Windows.Win32.UI.Accessibility.TreeScope.TreeScope_Descendants, app.Uia.Automation.CreatePropertyCondition(Windows.Win32.UI.Accessibility.UIA_PROPERTY_ID.UIA_NamePropertyId, "T3 Web")),
            TimeSpan.FromSeconds(30),
            "the tier disclosure",
            Ct);
        ((Windows.Win32.UI.Accessibility.IUIAutomationScrollItemPattern)tier.GetCurrentPattern(Windows.Win32.UI.Accessibility.UIA_PATTERN_ID.UIA_ScrollItemPatternId)).ScrollIntoView();
        await app.UntilAsync(static visible => visible.Any(static element => string.Equals(element.Name, "T3 Web", StringComparison.Ordinal)), "the tier disclosure in view", Ct);
        AssertDrawn(Keep(app, "desktop-graphite-workspaces-tiers"), ThemeTokens.Graphite, sidebar: true);

        // v11, stage D: Settings takes the sidebar's place, and the policy's mode is its Access section.
        (await app.ElementAsync("settings.section.access", Ct)).Invoke();
        await app.UntilAsync(static visible => visible.Any(static element => element.Name.StartsWith("Ask for permission: Asks before edits", StringComparison.Ordinal)), "the policy's mode", Ct);
        Assert.False((await app.ElementAsync("settings.mode", Ct)).Enabled);
        await app.UntilAsync(static visible => visible.Any(static element => string.Equals(element.AutomationId, "settings.mode.interactive", StringComparison.Ordinal)) && visible.Any(static element => string.Equals(element.Name, "Settings", StringComparison.Ordinal) && element.ControlType == Windows.Win32.UI.Accessibility.UIA_CONTROLTYPE_ID.UIA_TextControlTypeId), "the page at its top", Ct);
        AssertDrawn(Keep(app, "desktop-graphite-settings-mode"), ThemeTokens.Graphite, sidebar: true);
    }

    [Fact]
    public async Task The_models_page_shows_the_hosts_profiles_in_words_and_says_when_none_is_in_use()
    {
        // C31: the test Host is started without a model, so no profile is in use and the page says so.
        await using DesktopHost host = await DesktopHost.StartAsync(Ct);
        await using DesktopApp app = await DesktopApp.LaunchAsync(host.Options.DataDirectory, Ct);

        // Without a session the model picker is not shown; Settings leads to the page (C33).
        (await app.ElementAsync("sidebar.settings", Ct)).Invoke();
        (await app.ElementAsync("settings.models", Ct)).Invoke();
        // v11, stage D: Models is an area of topics. Providers lists Anthropic, its models once a key is kept; Local models keeps the local
        // profile's card id; Defaults says when no model is in use.
        Assert.StartsWith("Anthropic, no key", (await app.ElementAsync("models.provider.anthropic", Ct)).Name, StringComparison.Ordinal);
        await app.UntilAsync(static visible => visible.Any(static element => string.Equals(element.Name, "Providers", StringComparison.Ordinal) && element.ControlType == Windows.Win32.UI.Accessibility.UIA_CONTROLTYPE_ID.UIA_TextControlTypeId), "the page at its top", Ct);
        AssertDrawn(Keep(app, "desktop-graphite-models"), ThemeTokens.Graphite, sidebar: true);
        (await app.ElementAsync("settings.topic.local", Ct)).Invoke();
        await app.ElementAsync("models.card.local", Ct);
        (await app.ElementAsync("settings.topic.defaults", Ct)).Invoke();
        Assert.StartsWith("No model is chosen yet, so sessions cannot talk to one.", (await app.ElementAsync("models.none", Ct)).Name, StringComparison.Ordinal);
        (await app.ElementAsync("settings.topic.local", Ct)).Invoke();
        await app.ElementAsync("models.card.local", Ct);

        // Back is at the top of the section list (v11, stage D).
        (await app.ElementAsync("settings.back", Ct)).Invoke();
        await app.UntilAsync(static visible => !visible.Any(static element => string.Equals(element.AutomationId, "models.card.local", StringComparison.Ordinal)), "the sessions again", Ct);
    }

    [Fact]
    public async Task Settings_and_the_state_without_a_Host_are_drawn_in_Graphite()
    {
        await using (DesktopHost host = await DesktopHost.StartAsync(Ct))
        {
            await using DesktopApp app = await DesktopApp.LaunchAsync(host.Options.DataDirectory, Ct);
            (await app.ElementAsync("sidebar.settings", Ct)).Invoke();
            (await app.ElementAsync("settings.section.appearance", Ct)).Invoke();
            await app.ElementAsync("settings.theme.graphite", Ct);

            AssertDrawn(Keep(app, "desktop-graphite-settings"), ThemeTokens.Graphite, sidebar: true);
        }

        string alone = TestManifest.CreateFolder("ag1s-desk-nohost-");
        try
        {
            await using DesktopApp without = await DesktopApp.LaunchAsync(Path.Combine(alone, "data"), Ct);
            await without.ElementAsync("state.start-host", Ct);

            AssertDrawn(Keep(without, "desktop-graphite-no-host"), ThemeTokens.Graphite, sidebar: true);
        }
        finally
        {
            TestManifest.DeleteFolder(alone);
        }
    }

    [Fact]
    public async Task A_narrow_window_folds_the_sidebar_behind_its_toggle()
    {
        await using DesktopHost host = await DesktopHost.StartAsync(Ct);
        _ = await host.CreateSessionAsync();
        await using DesktopApp app = await DesktopApp.LaunchAsync(host.Options.DataDirectory, Ct);
        await app.ElementAsync("sidebar.settings", Ct);

        Assert.True(UiNative.SetWindowPos(Handle(app), HWND.Null, 0, 0, 640, 720, SET_WINDOW_POS_FLAGS.SWP_NOMOVE | SET_WINDOW_POS_FLAGS.SWP_NOZORDER));
        await app.ElementAsync("shell.toggle-sidebar", Ct);
        await app.UntilAsync(static visible => !visible.Any(static element => string.Equals(element.AutomationId, "sidebar.settings", StringComparison.Ordinal)), "the sidebar folded", Ct);

        AssertDrawn(Keep(app, "desktop-graphite-narrow"), ThemeTokens.Graphite, sidebar: false);
    }

    private static void Choose(string dataDirectory, string theme)
    {
        string file = DisplayPreferences.FileIn(dataDirectory);
        Directory.CreateDirectory(Path.GetDirectoryName(file)!);
        File.WriteAllText(file, "theme=" + theme + "\n");
    }

    private static HWND Handle(DesktopApp app) => app.Window.CurrentNativeWindowHandle;

    /// <summary>Scrolls <paramref name="view"/> to its end, as a person would; a view whose content fits has nothing to scroll.</summary>
    private static void ScrollToEnd(Element view)
    {
        var scroll = (IUIAutomationScrollPattern)view.Native.GetCurrentPattern(UIA_PATTERN_ID.UIA_ScrollPatternId);
        if (scroll.CurrentVerticallyScrollable)
        {
            scroll.SetScrollPercent(-1, 100);
        }
    }

    private static WindowCapture Keep(DesktopApp app, string name)
    {
        WindowCapture capture = WindowCapture.Settled(Handle(app), TimeSpan.FromMilliseconds(400));
        string directory = Path.Combine(RepositoryPaths.Root, "artifacts", "ui", "P6");
        Directory.CreateDirectory(directory);
        capture.Save(Path.Combine(directory, name + ".png"));
        return capture;
    }

    private static void AssertDrawn(WindowCapture capture, ThemeTokens tokens, bool sidebar)
    {
        Assert.True(capture.Colours > 16, $"The window drew {capture.Colours} colours.");
        if (ContrastThemeOn())
        {
            return;
        }

        Assert.True(capture.ShareOf(tokens.Background) > 0.2, $"{tokens.Background} covers {capture.ShareOf(tokens.Background):P1} of the window.");
        if (sidebar)
        {
            Assert.True(capture.ShareOf(tokens.Sidebar) > 0.05, $"{tokens.Sidebar} covers {capture.ShareOf(tokens.Sidebar):P1} of the window.");
        }
    }

    private static unsafe bool ContrastThemeOn()
    {
        var contrast = new HIGHCONTRASTW { cbSize = (uint)sizeof(HIGHCONTRASTW) };
        return UiNative.SystemParametersInfo(SYSTEM_PARAMETERS_INFO_ACTION.SPI_GETHIGHCONTRAST, contrast.cbSize, &contrast, default)
            && contrast.dwFlags.HasFlag(HIGHCONTRASTW_FLAGS.HCF_HIGHCONTRASTON);
    }
}
