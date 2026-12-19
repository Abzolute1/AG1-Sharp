using Ag1.Desktop.Presentation.Design;
using Ag1.Desktop.UiTests.Support;
using Ag1.Testing;

namespace Ag1.Desktop.UiTests.Evidence;

/// <summary>
/// The visual evidence of v11's chrome (stage A, 2026-12-02): the session panel open beside the conversation with the sidebar
/// marking a session that waits for the owner, the first launch with no session, and Settings in Tokyo and Light. Every step
/// goes through UI Automation; nothing types or presses a key. The captures are kept in <c>artifacts/ui/P6</c>.
/// </summary>
[Collection(SerialTiming.Name)]
public sealed class ChromeScreenshotTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public static TheoryData<string> OtherThemes => [nameof(ThemeChoice.Tokyo), nameof(ThemeChoice.Light)];

    [Fact]
    public async Task The_session_panel_opens_beside_the_conversation_and_the_sidebar_marks_what_waits_for_review()
    {
        await using DesktopHost host = await DesktopHost.StartAsync(Ct);
        string session = await host.CreateSessionAsync(DesktopHost.Script(
            Ag1.Testing.Models.ModelScript.Call(("t1", "todo", """{"op":"add","text":"Read the notes."}"""), ("t2", "todo", """{"op":"add","text":"Sort them by date."}""")),
            Ag1.Testing.Models.ModelScript.Say("The notes are read; sorting them next.")));
        await host.PromptAsync(session, "Sort the notes by date and put a short summary on top.");
        string review = await host.CreateSessionAsync(DesktopHost.Script(
            Ag1.Testing.Models.ModelScript.Call(("c1", "complete", """{"summary":"Fixed the error codes.","evidence":[]}""")),
            Ag1.Testing.Models.ModelScript.Say("Waiting for your review.")));
        await host.StartGoalAsync(review, "Fix the parser's error codes", planFirst: false);
        await using DesktopApp app = await DesktopApp.LaunchAsync(host.Options.DataDirectory, Ct);
        (await app.ElementAsync("sidebar.session." + session, Ct)).Select();
        await app.UntilAsync(static visible => visible.Any(static element => string.Equals(element.Name, "The notes are read; sorting them next.", StringComparison.Ordinal)), "the conversation", Ct);

        (await app.ElementAsync("details.toggle", Ct)).Invoke();
        await app.UntilAsync(static visible => visible.Any(static element => string.Equals(element.Name, "Not started: Sort them by date.", StringComparison.Ordinal)), "the todo over the message box", Ct);
        await app.ElementAsync("details.environment", Ct);
        // The narrow layout places the panel above the composer. The wide layout
        // gives it its own column. Exercise both independent of the runner's monitor.
        PolishCapture.Resize(app, ("compact", 1024, 768));
        WindowCapture compact = Keep(app, "desktop-graphite-panel-compact");
        Element smallPanel = await app.ElementAsync("details.pane", Ct);
        Element input = await app.ElementAsync("composer.input", Ct);
        Assert.True(smallPanel.Native.CurrentBoundingRectangle.bottom <= input.Native.CurrentBoundingRectangle.top, "The overlay covers the composer.");
        Assert.True(compact.Colours > 16, "The compact window was blank.");

        PolishCapture.Resize(app, ("wide", 1440, 900));
        WindowCapture capture = Keep(app, "desktop-graphite-panel");

        // The panel lies beside the conversation and the composer, covering neither.
        Element panel = await app.ElementAsync("details.pane", Ct);
        Element composer = await app.ElementAsync("composer.input", Ct);
        Assert.True(composer.Native.CurrentBoundingRectangle.right <= panel.Native.CurrentBoundingRectangle.left, "The composer reaches under the panel.");
        Assert.True(capture.ShareOf(ThemeTokens.Graphite.Sidebar) > 0.1, "The sidebar and the panel are not drawn in the sidebar's colour.");
    }

    [Fact]
    public async Task The_sessions_menu_and_the_access_picker_are_drawn_on_the_popover_surface()
    {
        await using DesktopHost host = await DesktopHost.StartAsync(Ct);
        string session = await host.CreateSessionAsync(DesktopHost.Script(Ag1.Testing.Models.ModelScript.Say("Done.")));
        await host.PromptAsync(session, "Tidy the notes.");
        await using DesktopApp app = await DesktopApp.LaunchAsync(host.Options.DataDirectory, Ct);
        (await app.ElementAsync("sidebar.session." + session, Ct)).Select();
        await app.UntilAsync(static visible => visible.Any(static element => string.Equals(element.Name, "Done.", StringComparison.Ordinal)), "the conversation", Ct);

        (await app.ElementAsync("session.title", Ct)).Invoke();
        await app.ElementAsync("session.record", Ct);
        Keep(app, "desktop-graphite-menu");
        (await app.ElementAsync("session.panel", Ct)).Invoke();
        await app.ElementAsync("details.pane", Ct);

        (await app.ElementAsync("composer.access", Ct)).Invoke();
        await app.ElementAsync("composer.access.plan", Ct);
        Keep(app, "desktop-graphite-access");
    }

    [Fact]
    public async Task The_first_launch_without_a_session_says_so_quietly()
    {
        await using DesktopHost host = await DesktopHost.StartAsync(Ct);
        await using DesktopApp app = await DesktopApp.LaunchAsync(host.Options.DataDirectory, Ct);
        await app.UntilAsync(static visible => visible.Any(static element => string.Equals(element.Name, "No sessions yet", StringComparison.Ordinal)), "the empty state", Ct);

        WindowCapture capture = Keep(app, "desktop-graphite-empty");
        Assert.True(capture.ShareOf(ThemeTokens.Graphite.Background) > 0.2);
    }

    [Theory]
    [MemberData(nameof(OtherThemes))]
    public async Task Settings_are_drawn_in_each_theme_with_squared_choices(string theme)
    {
        ThemeTokens tokens = ThemeTokens.All.Single(candidate => string.Equals(candidate.Name, theme, StringComparison.Ordinal));
        await using DesktopHost host = await DesktopHost.StartAsync(Ct);
        string file = DisplayPreferences.FileIn(host.Options.DataDirectory);
        Directory.CreateDirectory(Path.GetDirectoryName(file)!);
        await File.WriteAllTextAsync(file, "theme=" + theme + "\n", Ct);
        await using DesktopApp app = await DesktopApp.LaunchAsync(host.Options.DataDirectory, Ct);

        (await app.ElementAsync("sidebar.settings", Ct)).Invoke();
        (await app.ElementAsync("settings.section.appearance", Ct)).Invoke();
        await app.ElementAsync("settings.theme", Ct);
        WindowCapture capture = Keep(app, "desktop-" + theme.ToLowerInvariant() + "-settings");
        Assert.True(capture.ShareOf(tokens.Background) > 0.2, $"{tokens.Background} covers {capture.ShareOf(tokens.Background):P1} of the window.");
    }

    private static WindowCapture Keep(DesktopApp app, string name)
    {
        WindowCapture capture = WindowCapture.Settled(app.Window.CurrentNativeWindowHandle, TimeSpan.FromMilliseconds(400));
        string directory = Path.Combine(RepositoryPaths.Root, "artifacts", "ui", "P6");
        Directory.CreateDirectory(directory);
        capture.Save(Path.Combine(directory, name + ".png"));
        return capture;
    }
}
