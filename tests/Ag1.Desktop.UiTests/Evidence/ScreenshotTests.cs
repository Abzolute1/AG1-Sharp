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
        Element work = shown.First(static element => element.AutomationId.StartsWith("conversation.work.trn_", StringComparison.Ordinal));
        Assert.StartsWith("Listed a folder, searched the files, a file could not be read", work.Name, StringComparison.Ordinal);
        Assert.Contains("missing.txt", work.Name, StringComparison.Ordinal);
        Assert.EndsWith("· 3 steps", work.Name, StringComparison.Ordinal);
        AssertDrawn(Keep(app, "desktop-graphite-work-folded"), ThemeTokens.Graphite, sidebar: true);
        work.Invoke();
        static bool IsCall(Element element) => element.AutomationId.StartsWith("conversation.call.trn_", StringComparison.Ordinal);
        IReadOnlyList<Element> open = await app.UntilAsync(static visible => visible.Count(IsCall) == 3, "the three calls", Ct);
        Assert.Equal(["Listed the folder. Nothing found", "Searched for “absent-word”. Nothing found", "Read missing.txt. Failed"],
            open.Where(IsCall).Select(static element => element.Name), StringComparer.Ordinal);
        AssertDrawn(Keep(app, "desktop-graphite-work-open"), ThemeTokens.Graphite, sidebar: true);
    }

    [Fact]
    public async Task The_todo_list_shows_over_the_message_box_the_panel_never_opens_by_itself_and_ctrl_d_closes_it()
    {
        // C23 and C33: the model's todo list, through a real Host; since 2026-12-10 it is the live list joined to the message box, and
        // the session panel no longer has a Todo of its own.
        await using DesktopHost host = await DesktopHost.StartAsync(Ct);
        string session = await host.CreateSessionAsync(DesktopHost.Script(
            Ag1.Testing.Models.ModelScript.Call(("t1", "todo", """{"op":"add","text":"Read the notes."}"""), ("t2", "todo", """{"op":"add","text":"Write a summary."}""")),
            Ag1.Testing.Models.ModelScript.Say("Planned.")));
        await host.PromptAsync(session, "Plan it.");
        await using DesktopApp app = await Keyboard.LaunchAsync(host.Options.DataDirectory, Ct);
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
        Keyboard.Press(app, Windows.Win32.UI.Input.KeyboardAndMouse.VIRTUAL_KEY.VK_D, control: true);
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
            Ag1.Testing.Models.ModelScript.Call(("e3", "complete", """{"summary":"Recorded partial progress.","evidence":[]}""")),
            Ag1.Testing.Models.ModelScript.Say("Done.")));
        // Episodes are goal tools. A goal with no verifier waits for the owner's review.
        await host.StartGoalAsync(session, "Fix it.", planFirst: false);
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
            Ag1.Testing.Models.ModelScript.Call(("p1", "submit_plan", """{"op":"add","items":[{"text":"List the notes.","produces":["docs/index.md"],"check":"Get-Content docs/index.md","expect":"Notes"},{"text":"Sort them by date.","produces":["docs/notes.md"],"check":"Get-Content docs/notes.md","expect":"Notes","after":["S1"]},{"text":"Write the summary.","produces":["docs/summary.md"],"check":"Get-Content docs/summary.md","expect":"Summary","after":["S2"]}]}""")),
            Ag1.Testing.Models.ModelScript.Call(("p2", "submit_plan", """{"op":"submit","title":"Tidy the notes"}""")),
            // This plan is still in progress. Supply the three text-only follow-ups at which the goal driver yields.
            Ag1.Testing.Models.ModelScript.Say("Planned."),
            Ag1.Testing.Models.ModelScript.Say("The script is ready."),
            Ag1.Testing.Models.ModelScript.Say("The notes are still in their original order."),
            Ag1.Testing.Models.ModelScript.Say("I’ll check the index before writing a summary.")));
        await host.PromptAsync(session, "Write the notes and the script.");
        await host.StartGoalAsync(session, "Tidy the notes", planFirst: true);
        await using DesktopApp app = await Keyboard.LaunchAsync(host.Options.DataDirectory, Ct);
        (await app.ElementAsync("sidebar.session." + session, Ct)).Select();

        (await app.ElementAsync("details.toggle", Ct)).Invoke();
        Element totals = await SettingsScroll.WithinAsync(app, "details.views", static element => element.AutomationId is "details.changes", "the session's change totals", Ct, whole: true);
        Assert.Equal("2 files changed, 5 lines added, 0 removed", totals.Name);
        (await app.ElementAsync("details.changes.review", Ct)).Invoke();
        // The unstyled ItemsControl can be absent from UIA's control view. Read the actual rows it exposes.
        await app.UntilAsync(static visible => visible.Any(static item => item is { AutomationId: "details.changes.review", Name: "Hide changed files" }), "the review list to open", Ct);
        await app.ElementAsync("details.changes.file", Ct);
        IReadOnlyList<Element> files = await app.UntilAsync(static visible => visible.Count(static e => string.Equals(e.AutomationId, "details.changes.file", StringComparison.Ordinal)) == 2, "both files", Ct);
        Assert.Contains(files, static e => string.Equals(e.AutomationId, "details.changes.file", StringComparison.Ordinal) && e.Name.Contains("docs/notes.md", StringComparison.Ordinal) && e.Name.Contains("4 lines added, 0 removed", StringComparison.Ordinal));
        Assert.Contains(files, static e => string.Equals(e.AutomationId, "details.changes.file", StringComparison.Ordinal) && e.Name.Contains("src/tidy.ps1", StringComparison.Ordinal) && e.Name.Contains("1 line added, 0 removed", StringComparison.Ordinal));
        AssertDrawn(Keep(app, "desktop-graphite-changes"), ThemeTokens.Graphite, sidebar: true);
        files.First(static e => string.Equals(e.AutomationId, "details.changes.file", StringComparison.Ordinal)
            && e.Name.Contains("docs/notes.md", StringComparison.Ordinal)).Invoke();
        await app.UntilAsync(static visible => visible.Any(static element => string.Equals(element.Name, "Added: # Notes", StringComparison.Ordinal)), "the notes' diff", Ct);
        if (Element.Find(app.Uia, app.Window, "details.pane") is not null)
        {
            (await app.ElementAsync("details.toggle", Ct)).Invoke();
        }

        // The record is opened on purpose, from the session title's menu (C33).
        (await app.ElementAsync("session.title", Ct)).Invoke();
        (await app.ElementAsync("session.record", Ct)).Invoke();
        (await app.ElementAsync("details.tab.plans", Ct)).Select();
        IReadOnlyList<Element> plans = await app.UntilAsync(static visible => visible.Any(static element => element.AutomationId.StartsWith("details.plan.pln_", StringComparison.Ordinal)), "the plan's row", Ct);
        plans.First(static element => element.AutomationId.StartsWith("details.plan.pln_", StringComparison.Ordinal)).Invoke();
        await app.UntilAsync(static visible => visible.Any(static element => string.Equals(element.Name, "S3: Write the summary.", StringComparison.Ordinal)), "the plan's text", Ct);
        AssertDrawn(Keep(app, "desktop-graphite-details-plan"), ThemeTokens.Graphite, sidebar: true);

        (await app.ElementAsync("details.tab.history", Ct)).Select();
        IReadOnlyList<Element> history = await app.UntilAsync(static visible => visible.Any(static element => element.Name.EndsWith(", Turn started. Open in Advanced", StringComparison.Ordinal)), "the history", Ct);
        history.First(static element => element.Name.EndsWith(", Turn started. Open in Advanced", StringComparison.Ordinal)).Focus();
        Keyboard.Press(app, Windows.Win32.UI.Input.KeyboardAndMouse.VIRTUAL_KEY.VK_RETURN);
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

        Element status = await app.ElementAsync("composer.goal.status", Ct);
        Assert.Null(Element.Find(app.Uia, app.Window, "details.pane"));
        Assert.Contains("Tidy the notes", status.Name, StringComparison.Ordinal);
        AssertDrawn(Keep(app, "desktop-graphite-goal-strip"), ThemeTokens.Graphite, sidebar: true);
        status.Invoke();
        await app.ElementAsync("details.review", Ct);
        Assert.Equal("The model's own account, not verified", (await app.ElementAsync("details.review.summary", Ct)).Name);

        // Review comes first so the decision is reachable above the progress breakdown.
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
        await SettingsScroll.WaitForToolchainsAsync(app, Ct);
        AssertDrawn(Keep(app, "desktop-graphite-workspaces"), ThemeTokens.Graphite, sidebar: true);

        await SettingsScroll.RevealAsync(app, static element => string.Equals(element.Name, "T3 Web", StringComparison.Ordinal), "the tier disclosure", Ct);
        AssertDrawn(Keep(app, "desktop-graphite-workspaces-tiers"), ThemeTokens.Graphite, sidebar: true);

        // v11, stage D: Settings takes the sidebar's place, and the policy's mode is its Access section.
        (await app.ElementAsync("settings.section.access", Ct)).Invoke();
        Element locked = await app.ElementAsync("settings.mode.locked-down", Ct);
        Assert.StartsWith("Locked down: Asks before every change and command", locked.Name, StringComparison.Ordinal);
        Assert.False(locked.Enabled);
        Assert.False((await app.ElementAsync("settings.mode.standard", Ct)).Enabled);
        Assert.Equal("Access", (await app.ElementAsync("settings.title", Ct)).Name);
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
        Assert.StartsWith("Anthropic, no key", (await SettingsScroll.RevealAsync(app, "models.provider.anthropic", Ct)).Name, StringComparison.Ordinal);
        AssertDrawn(Keep(app, "desktop-graphite-models"), ThemeTokens.Graphite, sidebar: true);
        Assert.StartsWith("Add a provider key below or use a model on this PC.", (await SettingsScroll.RevealAsync(app, "models.none", Ct)).Name, StringComparison.Ordinal);
        (await SettingsScroll.RevealAsync(app, "models.defaults.local", Ct)).Invoke();
        await app.ElementAsync("localmodels.add", Ct);

        // Back is at the top of the section list (v11, stage D).
        (await app.ElementAsync("settings.back", Ct)).Invoke();
        await app.UntilAsync(static visible => !visible.Any(static element => string.Equals(element.AutomationId, "localmodels.add", StringComparison.Ordinal)), "the sessions again", Ct);
    }

    [Fact]
    public async Task Settings_and_the_state_without_a_Host_are_drawn_in_Graphite()
    {
        await using (DesktopHost host = await DesktopHost.StartAsync(Ct))
        {
            await using DesktopApp app = await DesktopApp.LaunchAsync(host.Options.DataDirectory, Ct);
            (await app.ElementAsync("sidebar.settings", Ct)).Invoke();
            (await app.ElementAsync("settings.section.appearance", Ct)).Invoke();
            await app.ElementAsync("settings.theme", Ct);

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
