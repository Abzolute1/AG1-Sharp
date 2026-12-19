using Ag1.Contracts.Ipc;
using Ag1.Contracts.Tools;
using Ag1.Desktop.UiTests.Support;
using Ag1.Domain.Ids;
using Ag1.Testing;
using Windows.Win32.UI.Accessibility;

namespace Ag1.Desktop.UiTests.Evidence;

/// <summary>
/// What the Host gained on 2026-12-03, as the app draws it against a scripted Host (the board's scene, <see cref="BoardScene"/>), one
/// capture per item in <c>artifacts/ui/wiring</c>: a command in the model's own words; opened rows showing what their steps gave; files
/// attached to a message; the branch from the Host; and Settings' Defaults, Working memory, Usage and cost, MCP servers and a finished
/// download, each Settings page fed the scripted data of a debug build's <c>AG1S_DESKTOP_SAMPLES</c>. Each also checks what it can read
/// through UI Automation. All of it is test data.
/// </summary>
[Collection(SerialTiming.Name)]
public sealed class WiringBoardTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static string Captures => Path.Combine(RepositoryPaths.Root, "artifacts", "ui", "wiring");

    [Fact]
    public async Task The_work_list_says_the_models_words_and_opened_rows_show_what_their_steps_gave()
    {
        var scene = new BoardScene(TimeProvider.System.GetUtcNow());
        await using ScriptedHost host = ScriptedHost.Start(scripted =>
        {
            scene.Serve(scripted);
            scripted.Answer<CallResultReadBody, CallResultBody>(UiMethods.ConversationResult, read => Result(scene, read));
        });
        SessionBoardTests.Board(host.DataDirectory);
        await using DesktopApp app = await DesktopApp.LaunchAsync(host.DataDirectory, Ct);
        string turn = TypedId.Format(scene.Turn);
        await SessionBoardTests.Shown(app, host, async () =>
        {
            (await app.ElementAsync("sidebar.session." + TypedId.Format(scene.Tidy), Ct)).Select();

            // A work group is folded from the start, and what still runs is the running line's and draws no row (9f9f49df and D-P8-65,
            // 2026-12-04): the group's line opens it to its finished rows, a finished command named in the model's words.
            (await app.ElementAsync("conversation.work." + turn, Ct)).Invoke();
            Assert.Equal("Checked the working tree for other changes", (await app.ElementAsync("conversation.call." + turn + ".c4", Ct)).Name);
            await host.SendAsync(UiMethods.TurnTool, new TurnToolBody(scene.Tidy, scene.Turn, "shell", "started", "dotnet test tests/Notes.Tests --filter Dates", Description: "Run the date tests"));
            await app.UntilAsync(static visible => visible.Any(static element => string.Equals(element.AutomationId, "conversation.live.now", StringComparison.Ordinal) && element.Name.StartsWith("Running commands", StringComparison.Ordinal)), "the running line for the two commands", Ct);
        });
        Keep(app, "1-command-in-its-own-words");

        await SessionBoardTests.Shown(app, host, async () =>
        {
            (await app.ElementAsync("conversation.call." + turn + ".c3", Ct)).Invoke();
            (await app.ElementAsync("conversation.call." + turn + ".c4", Ct)).Invoke();
            await app.ElementAsync("conversation.call." + turn + ".c3.result.heading", Ct);
            await app.ElementAsync("conversation.call." + turn + ".c4.result", Ct);
        });
        Keep(app, "2-opened-rows-show-what-they-gave");
        Assert.Equal("Finished", (await app.ElementAsync("conversation.call." + turn + ".c4.result.heading", Ct)).Name);
    }

    [Fact]
    public async Task Files_are_attached_above_the_input_and_a_sent_messages_files_are_named_under_it()
    {
        var scene = new BoardScene(TimeProvider.System.GetUtcNow());
        string prompt = scene.TidyTurn().Prompt + "\n\n" + AttachedFileBlocks.Lead + "\n\n" + AttachedFileBlocks.Block("NOTES.md", "{}") + "\n\n" + AttachedFileBlocks.Block("notes/2026-11.md", "{}");
        await using ScriptedHost host = ScriptedHost.Start(scripted =>
        {
            scene.Serve(scripted);
            scripted.Answer(UiMethods.ConversationRead, new ConversationBody([scene.TidyTurn() with { Prompt = prompt }], More: false));
        });
        string notes = scene.Notes.RootPath;
        await File.WriteAllTextAsync(Path.Combine(notes, "plan.md"), "# Plan\n- sort\n", Ct);
        await File.WriteAllBytesAsync(Path.Combine(notes, "photo.png"), [0x89, 0x50, 0x4E, 0x47, 0, 0, 0, 0], Ct);
        SessionBoardTests.Board(host.DataDirectory);
        await using DesktopApp app = await DesktopApp.LaunchAsync(host.DataDirectory, Ct);
        await SessionBoardTests.Shown(app, host, async () =>
        {
            (await app.ElementAsync("sidebar.session." + TypedId.Format(scene.Tidy), Ct)).Select();
            await app.ElementAsync("conversation.prompt." + TypedId.Format(scene.Turn) + ".files", Ct);
            await PickAsync(app, Path.Combine(notes, "plan.md"));
            await app.UntilAsync(static visible => visible.Any(static element => string.Equals(element.Name, "plan.md", StringComparison.Ordinal)), "plan.md attached", Ct);
            await PickAsync(app, Path.Combine(notes, "photo.png"));
            await app.ElementAsync("composer.attachments.problem", Ct);
        });
        Keep(app, "3-attached-files");
        Assert.Equal("Attached: NOTES.md, notes/2026-11.md", (await app.ElementAsync("conversation.prompt." + TypedId.Format(scene.Turn) + ".files", Ct)).Name);
    }

    [Fact]
    public async Task The_branch_line_is_the_Hosts()
    {
        var scene = new BoardScene(TimeProvider.System.GetUtcNow());
        await using ScriptedHost host = ScriptedHost.Start(scene.Serve);
        SessionBoardTests.Board(host.DataDirectory);
        await using DesktopApp app = await DesktopApp.LaunchAsync(host.DataDirectory, Ct);
        await SessionBoardTests.Shown(app, host, async () =>
        {
            (await app.ElementAsync("sidebar.session." + TypedId.Format(scene.Tidy), Ct)).Select();
            await SessionBoardTests.OpenPanelAsync(app);
            await app.ElementAsync("details.branch", Ct);
        });
        Keep(app, "4-branch-from-the-host");
        Assert.Equal("Branch main", (await app.ElementAsync("details.branch", Ct)).Name);
        Assert.False(Directory.Exists(Path.Combine(scene.Notes.RootPath, ".git")));
    }

    [Fact]
    public async Task Settings_use_the_Hosts_new_answers()
    {
        var scene = new BoardScene(TimeProvider.System.GetUtcNow());
        await using ScriptedHost host = ScriptedHost.Start(scene.Serve);
        SessionBoardTests.Board(host.DataDirectory);
        await using DesktopApp app = await DesktopApp.LaunchAsync(host.DataDirectory, unseen: true, new Dictionary<string, string>(StringComparer.Ordinal) { ["AG1S_DESKTOP_SAMPLES"] = "1" }, Ct);
        (await app.ElementAsync("sidebar.settings", Ct)).Invoke();
        (await app.ElementAsync("settings.models", Ct)).Invoke();

        await SettingsScroll.RevealAsync(app, "models.default-level.claude-opus-5-5", Ct);
        await SettingsScroll.RevealAsync(app, "models.default-ultra", Ct, whole: true);
        Keep(app, "5-defaults-level-and-ultra");

        (await app.ElementAsync("settings.topic.memory", Ct)).Invoke();
        await app.UntilAsync(static visible => visible.Any(static element => element.Name.Contains("Kept at 180K", StringComparison.Ordinal)), "the Host's reason", Ct);
        Keep(app, "6-working-memory-reasons");

        (await app.ElementAsync("settings.topic.usage", Ct)).Invoke();
        await app.ElementAsync("usage.cost", Ct);
        await ScrollAsync(app, 35);
        Keep(app, "7-usage-names-from-the-host");

        (await app.ElementAsync("settings.topic.mcp", Ct)).Invoke();
        (await SettingsScroll.RevealAsync(app, "mcp.server.notes", Ct)).Invoke();
        await SettingsScroll.RevealAsync(app, "mcp.server.notes.approve.append_note", Ct);
        (await SettingsScroll.RevealAsync(app, "mcp.add", Ct)).Invoke();
        (await SettingsScroll.RevealAsync(app, "mcp.add.kind.address", Ct)).Select();
        (await SettingsScroll.RevealAsync(app, "mcp.add.name", Ct)).SetValue("docs");
        (await SettingsScroll.RevealAsync(app, "mcp.add.address", Ct)).SetValue("https://mcp.example.com/mcp");
        (await SettingsScroll.RevealAsync(app, "mcp.add.test", Ct)).Invoke();
        await SettingsScroll.RevealAsync(app, static element => element.AutomationId is "mcp.add.test.result"
            && element.Name.StartsWith("Worked.", StringComparison.Ordinal), "the test before saving", Ct);
        Keep(app, "8-mcp-test-before-saving");
        (await SettingsScroll.RevealAsync(app, "mcp.add.cancel", Ct)).Invoke();
        await SettingsScroll.RevealAsync(app, "mcp.server.notes.approve.append_note", Ct, whole: true);
        Keep(app, "8-mcp-approve-in-the-app");

        // Local models, where the backends live since b5547f3a.
        (await app.ElementAsync("settings.topic.local", Ct)).Invoke();
        await SettingsScroll.RevealAsync(app, "localmodels.download.dl-llama.pause", Ct);
        DownloadBody tested = Ag1.Desktop.Presentation.Pages.BackendSamples.Downloading with { Id = "dl-tested", Title = "llama.cpp b12606 (CUDA 12)" };
        await host.SendAsync(LocalMethods.DownloadProgress, tested);
        await SettingsScroll.RevealAsync(app, "localmodels.download.dl-tested.pause", Ct);
        await host.SendAsync(LocalMethods.DownloadProgress, tested with { Stage = DownloadStages.Ready, Reason = "llama.cpp b12606 (CUDA 12) is ready and is the default backend.", Result = "b12606" });
        await SettingsScroll.RevealAsync(app, "backends.backend.b12606.name", Ct);
        Keep(app, "9-download-finished");
    }

    /// <summary>The scene's stored results: the search's hits and the check of the tree, as the tools recorded them.</summary>
    private static CallResultBody Result(BoardScene scene, CallResultReadBody read)
    {
        string text = read.CallId switch
        {
            "c3" => """{"matches":[{"file":"NOTES.md","line":3,"text":"## 2026-11-27","isContext":false},{"file":"NOTES.md","line":6,"text":"## 2026-11-28","isContext":false},{"file":"notes/2026-11.md","line":1,"text":"## 2026-11-02","isContext":false}],"filesSearched":2,"filesSkipped":0,"truncated":false,"output":"content"}""",
            "c4" => """{"shell":"pwsh","exitCode":0,"timedOut":false,"outputLimit":false,"outputBytes":40,"outputSha256":"00","tail":" M NOTES.md\n M notes/2026-11.md\n"}""",
            _ => string.Empty,
        };
        string tool = string.Equals(read.CallId, "c3", StringComparison.Ordinal) ? "grep" : "shell";
        return new CallResultBody(scene.Tidy, scene.Turn, read.Request ?? 1, read.CallId, tool, CallOutcomes.Done, text, 0, text.Length);
    }

    /// <summary>Attaches <paramref name="file"/> through the composer's plus and Windows' own file dialog, as a person would.</summary>
    private static async Task PickAsync(DesktopApp app, string file)
    {
        (await app.ElementAsync("composer.attach", Ct)).Invoke();
        IUIAutomationElement dialog = await app.Uia.UntilAsync(() => Dialog(app), TimeSpan.FromSeconds(30), "the file dialog", Ct);
        IUIAutomationElement name = await app.Uia.UntilAsync(() => ById(app, dialog, "1148", UIA_CONTROLTYPE_ID.UIA_EditControlTypeId), TimeSpan.FromSeconds(30), "the file name box", Ct);
        Element box = Element.Of(name);
        box.SetValue(file);
        IUIAutomationElement open = await app.Uia.UntilAsync(() => ById(app, dialog, "1", UIA_CONTROLTYPE_ID.UIA_ButtonControlTypeId), TimeSpan.FromSeconds(30), "the Open button", Ct);
        Element.Of(open).Invoke();
        await app.Uia.UntilAsync(() => Dialog(app) is null ? app.Window : null, TimeSpan.FromSeconds(30), "the file dialog to close", Ct);
    }

    private static IUIAutomationElement? Dialog(DesktopApp app) =>
        app.Window.FindFirst(TreeScope.TreeScope_Children, app.Uia.Automation.CreatePropertyCondition(UIA_PROPERTY_ID.UIA_ClassNamePropertyId, "#32770"))
        ?? app.Uia.Root.FindFirst(TreeScope.TreeScope_Children, app.Uia.Automation.CreateAndCondition(
            app.Uia.Automation.CreatePropertyCondition(UIA_PROPERTY_ID.UIA_ProcessIdPropertyId, app.Window.CurrentProcessId),
            app.Uia.Automation.CreatePropertyCondition(UIA_PROPERTY_ID.UIA_ClassNamePropertyId, "#32770")));

    private static IUIAutomationElement? ById(DesktopApp app, IUIAutomationElement root, string id, UIA_CONTROLTYPE_ID type) =>
        root.FindFirst(TreeScope.TreeScope_Descendants, app.Uia.Automation.CreateAndCondition(
            app.Uia.Automation.CreatePropertyCondition(UIA_PROPERTY_ID.UIA_AutomationIdPropertyId, id),
            app.Uia.Automation.CreatePropertyCondition(UIA_PROPERTY_ID.UIA_ControlTypePropertyId, (int)type)));

    /// <summary>Scrolls the Settings column to <paramref name="percent"/> of its height and waits until it is there.</summary>
    private static async Task ScrollAsync(DesktopApp app, double percent)
    {
        var scroll = (IUIAutomationScrollPattern)(await app.ElementAsync("settings.scroll", Ct)).Native.GetCurrentPattern(UIA_PATTERN_ID.UIA_ScrollPatternId);
        if (scroll.CurrentVerticallyScrollable == 0)
        {
            return;
        }

        scroll.SetScrollPercent(-1, percent);
        _ = await app.Uia.UntilAsync(() => Math.Abs(scroll.CurrentVerticalScrollPercent - percent) < 1 ? app.Window : null, TimeSpan.FromSeconds(30), "Settings scrolled", Ct);
    }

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

        Directory.CreateDirectory(Captures);
        capture.Save(Path.Combine(Captures, name + ".png"));
        Assert.True(capture.Colours > 16, $"The window drew {capture.Colours} colours.");
    }
}
