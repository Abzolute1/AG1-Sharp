using Ag1.Contracts.Ipc;
using Ag1.Desktop.UiTests.Support;
using Ag1.Domain.Ids;
using Ag1.Testing;

namespace Ag1.Desktop.UiTests.Evidence;

/// <summary>
/// The session view drawn as the approved board shows it (Session-v11, 2026-12-03), against a scripted Host: the work list, the right
/// panel with the context opened, the composer and the sidebar. The captures go to <c>artifacts/ui/session-v11</c>, to be compared with
/// the board's own render by eye; each test also checks what it can read through UI Automation.
/// </summary>
[Collection(SerialTiming.Name)]
public sealed class SessionBoardTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task The_running_session_is_drawn_as_the_board_shows_it()
    {
        var scene = new BoardScene(TimeProvider.System.GetUtcNow());
        await using ScriptedHost host = ScriptedHost.Start(scene.Serve);
        Board(host.DataDirectory);
        await using DesktopApp app = await DesktopApp.LaunchAsync(host.DataDirectory, Ct);
        await Shown(app, host, async () =>
        {
            (await app.ElementAsync("sidebar.session." + TypedId.Format(scene.Tidy), Ct)).Select();
            await app.UntilAsync(static visible => visible.Any(static element => element.AutomationId.StartsWith("conversation.work.", StringComparison.Ordinal)), "the work list", Ct);
            await OpenPanelAsync(app);
            await app.UntilAsync(static visible => visible.Any(static element => string.Equals(element.AutomationId, "details.context.stored", StringComparison.Ordinal)), "the context breakdown", Ct);
            await SettingsScroll.WithinAsync(app, "details.views", static element => element.AutomationId is "details.workers", "the workers", Ct);
        });
        Keep(app, "session");
    }

    [Fact]
    public async Task The_model_menu_its_effort_and_the_Ultra_switch_are_drawn_as_the_board_shows_them()
    {
        var scene = new BoardScene(TimeProvider.System.GetUtcNow());
        await using ScriptedHost host = ScriptedHost.Start(scripted =>
        {
            scene.Serve(scripted);
            scripted.Answer(UiMethods.ModelList, BoardScene.Models() with { InUse = "sonnet", Effort = "high" });
        });
        Board(host.DataDirectory);
        await using DesktopApp app = await DesktopApp.LaunchAsync(host.DataDirectory, Ct);
        await Shown(app, host, async () =>
        {
            (await app.ElementAsync("sidebar.session." + TypedId.Format(scene.Tidy), Ct)).Select();
            (await app.ElementAsync("composer.model", Ct)).Invoke();
            await app.UntilAsync(static visible => visible.Any(static element => string.Equals(element.AutomationId, "composer.model.ultra", StringComparison.Ordinal)), "the Ultra switch", Ct);
        });
        Keep(app, "model-menu");

        await Shown(app, host, async () =>
        {
            (await app.ElementAsync("composer.model.effort", Ct)).Invoke();
            await app.UntilAsync(static visible => visible.Any(static element => string.Equals(element.AutomationId, "composer.model.effort.slider", StringComparison.Ordinal)), "the effort slider", Ct);
        });
        Keep(app, "model-effort");
    }

    [Fact]
    public async Task The_access_menu_and_the_approval_sheet_are_drawn_as_the_board_shows_them()
    {
        var scene = new BoardScene(TimeProvider.System.GetUtcNow());
        await using ScriptedHost host = ScriptedHost.Start(scene.Serve);
        Board(host.DataDirectory);
        await using DesktopApp app = await Ag1.Desktop.UiTests.Support.Keyboard.LaunchAsync(host.DataDirectory, Ct);
        await Shown(app, host, async () =>
        {
            (await app.ElementAsync("sidebar.session." + TypedId.Format(scene.Tidy), Ct)).Select();
            (await app.ElementAsync("composer.access", Ct)).Invoke();
            await app.UntilAsync(static visible => visible.Any(static element => element.AutomationId.StartsWith("composer.access.", StringComparison.Ordinal)), "the access menu", Ct);
        });
        Keep(app, "access-menu");
        Ag1.Desktop.UiTests.Support.Keyboard.Press(app, Windows.Win32.UI.Input.KeyboardAndMouse.VIRTUAL_KEY.VK_ESCAPE);

        await host.SendAsync(UiMethods.ApprovalRequested, BoardScene.Question(scene.Tidy, TimeProvider.System.GetUtcNow()));
        await Shown(app, host, async () => await app.UntilAsync(static visible => visible.Any(static element => string.Equals(element.AutomationId, "approval.deny", StringComparison.Ordinal)), "the approval sheet", Ct));
        Keep(app, "approval");
    }

    [Fact]
    public async Task A_follow_up_written_while_the_turn_runs_is_queued_above_the_input()
    {
        var scene = new BoardScene(TimeProvider.System.GetUtcNow());


        await using ScriptedHost host = ScriptedHost.Start(scene.Serve);
        Board(host.DataDirectory);
        await using DesktopApp app = await Ag1.Desktop.UiTests.Support.Keyboard.LaunchAsync(host.DataDirectory, Ct);
        await Shown(app, host, async () =>
        {
            (await app.ElementAsync("sidebar.session." + TypedId.Format(scene.Tidy), Ct)).Select();
            await app.UntilAsync(static visible => visible.Any(static element => string.Equals(element.AutomationId, "composer.stop", StringComparison.Ordinal)), "the stop button of the running turn", Ct);
            Element input = await app.ElementAsync("composer.input", Ct);
            input.SetValue("Then add a line to the changelog.");
            input.Focus();
            Ag1.Desktop.UiTests.Support.Keyboard.Press(app, Windows.Win32.UI.Input.KeyboardAndMouse.VIRTUAL_KEY.VK_RETURN, control: true);
            await app.UntilAsync(static visible => visible.Any(static element => string.Equals(element.Name, "Then add a line to the changelog.", StringComparison.Ordinal) && element.AutomationId is "composer.queue.text"), "the queued follow-up", Ct);
        });
        Keep(app, "queued");
        Assert.False(host.WasCalled(UiMethods.PromptSend));


    }

    [Fact]
    public async Task The_sidebar_pins_archives_and_renames_in_place()
    {
        var scene = new BoardScene(TimeProvider.System.GetUtcNow());
        await using ScriptedHost host = ScriptedHost.Start(scripted =>
        {
            scene.Serve(scripted);
            scripted.Answer(UiMethods.SessionList, new SessionListBody([.. scene.Sessions().Select(session =>
                session.SessionId == scene.Journal ? session with { Pinned = true } : session.SessionId == scene.Release ? session with { Archived = true } : session)]));
        });
        Board(host.DataDirectory);
        await using DesktopApp app = await DesktopApp.LaunchAsync(host.DataDirectory, Ct);
        await Shown(app, host, async () =>
        {
            (await app.ElementAsync("sidebar.session." + TypedId.Format(scene.Tidy), Ct)).Select();
            (await app.ElementAsync("sidebar.options." + TypedId.Format(scene.Tokenizer), Ct)).Invoke();
            await app.UntilAsync(static visible => visible.Any(static element => string.Equals(element.AutomationId, "sidebar.options.rename", StringComparison.Ordinal)), "the row's menu", Ct);
        });
        Keep(app, "sidebar-menu");

        await Shown(app, host, async () =>
        {
            (await app.ElementAsync("sidebar.options.rename", Ct)).Invoke();
            await app.UntilAsync(visible => visible.Any(element => string.Equals(element.AutomationId, "sidebar.rename." + TypedId.Format(scene.Tokenizer), StringComparison.Ordinal)), "the rename field", Ct);
        });
        Keep(app, "sidebar-rename");
    }

    [Fact]
    public async Task With_no_model_at_all_the_first_screen_offers_the_two_ways_to_get_one()
    {
        var scene = new BoardScene(TimeProvider.System.GetUtcNow());
        await using ScriptedHost host = ScriptedHost.Start(scripted =>
        {
            scene.Serve(scripted);
            scripted.Answer(UiMethods.HostStatus, new HostStatusBody("scripted", Environment.ProcessId, IpcProtocol.OwnerRole, 1, 1, 0, Offline: true, Setup: new HostSetupBody(false, 0, [], [], false)))
                .Answer(UiMethods.SessionList, new SessionListBody([]))
                .Answer(UiMethods.ModelList, new ModelListBody([]));
        });
        Board(host.DataDirectory);
        await using DesktopApp app = await DesktopApp.LaunchAsync(host.DataDirectory, Ct);
        await Shown(app, host, async () => await app.UntilAsync(static visible => visible.Any(static element => string.Equals(element.AutomationId, "firstrun.provider", StringComparison.Ordinal)), "the first screen", Ct));
        Keep(app, "first-run");
        Assert.False(host.WasCalled(UiMethods.SessionCreate));
    }

    [Fact]
    public async Task A_row_opens_its_diff_in_place_and_the_window_holds_together_when_narrow()
    {
        var scene = new BoardScene(TimeProvider.System.GetUtcNow());
        await using ScriptedHost host = ScriptedHost.Start(scene.Serve);
        Board(host.DataDirectory);
        await using DesktopApp app = await DesktopApp.LaunchAsync(host.DataDirectory, Ct);
        string edit = "conversation.call." + TypedId.Format(scene.Turn) + ".c5";
        await Shown(app, host, async () =>
        {
            (await app.ElementAsync("sidebar.session." + TypedId.Format(scene.Tidy), Ct)).Select();
            Element work = await SettingsScroll.WithinAsync(app, "conversation.scroll", static element => element.AutomationId.StartsWith("conversation.work.", StringComparison.Ordinal), "the work list", Ct);
            if (!Element.Visible(app.Uia, app.Window).Any(static element => element.AutomationId.StartsWith("conversation.call.", StringComparison.Ordinal)))
            {
                work.Invoke();
            }

            (await SettingsScroll.WithinAsync(app, "conversation.scroll", element => string.Equals(element.AutomationId, edit, StringComparison.Ordinal), "the edit", Ct)).Invoke();
            string command = "conversation.call." + TypedId.Format(scene.Turn) + ".c4";
            (await SettingsScroll.WithinAsync(app, "conversation.scroll", element => string.Equals(element.AutomationId, command, StringComparison.Ordinal), "the command", Ct)).Invoke();
            await app.UntilAsync(static visible => visible.Any(static element => element.AutomationId.EndsWith(".c4.detail", StringComparison.Ordinal)), "the command's detail", Ct);
        });
        Keep(app, "work-row-open");
    }

    [Fact]
    public async Task The_session_holds_together_in_a_narrow_window()
    {
        var scene = new BoardScene(TimeProvider.System.GetUtcNow());
        await using ScriptedHost host = ScriptedHost.Start(scene.Serve);
        Board(host.DataDirectory, width: 1125, height: 875);
        await using DesktopApp app = await DesktopApp.LaunchAsync(host.DataDirectory, Ct);
        await Shown(app, host, async () =>
        {
            (await app.ElementAsync("sidebar.session." + TypedId.Format(scene.Tidy), Ct)).Select();
            await app.UntilAsync(static visible => visible.Any(static element => element.AutomationId.StartsWith("conversation.work.", StringComparison.Ordinal)), "the work list", Ct);
        });
        Keep(app, "narrow");
    }

    [Fact]
    public async Task The_sidebar_says_quietly_when_Windows_runs_short_of_room_for_new_folders()
    {
        var scene = new BoardScene(TimeProvider.System.GetUtcNow());
        await using ScriptedHost host = ScriptedHost.Start(scripted =>
        {
            scene.Serve(scripted);
            scripted.Answer(UiMethods.HostStatus, new HostStatusBody("scripted", Environment.ProcessId, IpcProtocol.OwnerRole, 1, 120, 5, Offline: true, Setup: new HostSetupBody(ModelReady: true, 4, ["anthropic"], ["llama-server"], FolderGranted: true, "qwen"), Sandboxes: new HostSandboxesBody(HostSandboxStates.Full, 2_238, 900, 1_800, "Windows has no room left for new sandboxes, so a folder you have not worked in since you signed in to Windows cannot run commands. Signing out of Windows and back in, or restarting, frees the room.")));
        });
        Board(host.DataDirectory);
        await using DesktopApp app = await DesktopApp.LaunchAsync(host.DataDirectory, Ct);
        await Shown(app, host, async () =>
        {
            (await app.ElementAsync("sidebar.session." + TypedId.Format(scene.Tidy), Ct)).Select();
            await app.ElementAsync("sidebar.sandboxes", Ct);
        });
        Keep(app, "sandboxes-full");
    }

    [Fact]
    public async Task A_session_with_no_turns_says_what_to_do_next()
    {
        var scene = new BoardScene(TimeProvider.System.GetUtcNow());
        await using ScriptedHost host = ScriptedHost.Start(scripted =>
        {
            scene.Serve(scripted);
            scripted.Answer(UiMethods.ConversationRead, new ConversationBody([], More: false));
        });
        Board(host.DataDirectory);
        await using DesktopApp app = await DesktopApp.LaunchAsync(host.DataDirectory, Ct);
        await Shown(app, host, async () =>
        {
            (await app.ElementAsync("sidebar.session." + TypedId.Format(scene.Journal), Ct)).Select();
            await app.ElementAsync("conversation.empty", Ct);
        });
        Keep(app, "empty-session");
    }

    /// <summary>Opens the session panel from the top bar unless it is open.</summary>
    internal static async Task OpenPanelAsync(DesktopApp app)
    {
        if (!Element.Visible(app.Uia, app.Window).Any(static element => string.Equals(element.AutomationId, "details.pane", StringComparison.Ordinal)))
        {
            (await app.ElementAsync("details.toggle", Ct)).Invoke();
        }
    }

    /// <summary>Runs <paramref name="steps"/>; when one times out, keeps what the window drew, its tree and the requests, to say why.</summary>
    internal static async Task Shown(DesktopApp app, ScriptedHost host, Func<Task> steps)
    {
        try
        {
            await steps();
        }
        catch (TimeoutException)
        {
            Keep(app, "failed", settled: false);
            string directory = Path.Combine(RepositoryPaths.Root, "artifacts", "ui", "session-v11");
            await File.WriteAllLinesAsync(
                Path.Combine(directory, "failed.txt"),
                [.. Element.Visible(app.Uia, app.Window).Select(static element => $"{element.ControlType} '{element.AutomationId}' '{element.Name}'"), "--- requests", .. host.Calls.Select(static call => call.Method)],
                Ct);
            throw;
        }
    }

    /// <summary>The board's window: 1440 by 900 at the owner's 125 %, the session panel open.</summary>
    internal static void Board(string dataDirectory, int width = 1800, int height = 1125)
    {
        string file = Ag1.Desktop.Presentation.Design.DisplayPreferences.FileIn(dataDirectory);
        Directory.CreateDirectory(Path.GetDirectoryName(file)!);
        File.WriteAllText(file, string.Create(System.Globalization.CultureInfo.InvariantCulture, $"window=20,20,{width},{height},False\npanel.open=True\n"));
    }

    internal static void Keep(DesktopApp app, string name, bool settled = true)
    {
        WindowCapture capture;
        try
        {
            capture = settled ? WindowCapture.Settled(app.Window.CurrentNativeWindowHandle, TimeSpan.FromMilliseconds(400)) : WindowCapture.Of(app.Window.CurrentNativeWindowHandle);
        }
        catch (TimeoutException)
        {
            // A running turn's ring turns and its time counts: the window is taken as it is.
            capture = WindowCapture.Of(app.Window.CurrentNativeWindowHandle);
        }

        string directory = Path.Combine(RepositoryPaths.Root, "artifacts", "ui", "session-v11");
        Directory.CreateDirectory(directory);
        capture.Save(Path.Combine(directory, name + ".png"));
        Assert.True(capture.Colours > 16, $"The window drew {capture.Colours} colours.");
    }
}
