using System.Globalization;
using Ag1.Contracts.Ipc;
using Ag1.Desktop.Presentation.Design;
using Ag1.Desktop.Presentation.Shell;
using Ag1.Desktop.UiTests.Support;
using Ag1.Testing;

namespace Ag1.Desktop.UiTests.Evidence;

/// <summary>
/// The start (2026-12-12) drawn by the real debug app, unseen, against a scripted Host with a model ready: the evening and the night
/// (the hour from <c>AG1S_DESKTOP_START_HOUR</c>), dark and light, at interface sizes of 100 and 150 %, with sessions in the closed sidebar;
/// and the very first open, a data directory never greeted and with no session, with its three points. Each capture is kept as
/// <c>&lt;state&gt;-&lt;theme&gt;-&lt;scale&gt;.png</c> in the folder <c>AG1_START_OUT</c> names, or <c>artifacts/start-screen/</c>, every
/// one a fresh open with both side panels closed, and one more with the sidebar opened by the title bar's toggle. Each also checks through
/// UI Automation that the keyboard is in the box and that opening the app made no session. Nothing here presses a key.
/// </summary>
[Collection(SerialTiming.Name)]
public sealed class StartScreenshotTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static string Root => Environment.GetEnvironmentVariable("AG1_START_OUT") is { Length: > 0 } folder ? folder : Path.Combine(RepositoryPaths.Root, "artifacts", "start-screen");

    public static TheoryData<string, string, int> Looks
    {
        get
        {
            var looks = new TheoryData<string, string, int>();
            foreach (string state in (string[])["evening", "night"])
            {
                foreach (string theme in (string[])[nameof(ThemeChoice.Graphite), nameof(ThemeChoice.Light)])
                {
                    looks.Add(state, theme, 100);
                    looks.Add(state, theme, 150);
                }
            }

            looks.Add("first", nameof(ThemeChoice.Graphite), 100);
            looks.Add("first", nameof(ThemeChoice.Light), 100);
            return looks;
        }
    }

    [Theory]
    [MemberData(nameof(Looks))]
    public async Task The_start_is_drawn_with_the_keyboard_in_its_box(string state, string theme, int scale)
    {
        bool first = string.Equals(state, "first", StringComparison.Ordinal);
        var scene = new BoardScene(TimeProvider.System.GetUtcNow());
        await using ScriptedHost host = ScriptedHost.Start(scripted =>
        {
            scene.Serve(scripted);
            scripted.Answer(UiMethods.HostStatus, new HostStatusBody("scripted", Environment.ProcessId, IpcProtocol.OwnerRole, 1, 1, 0, Offline: true, Setup: new HostSetupBody(true, 1, ["anthropic"], [], true, "sonnet")));
            if (first)
            {
                scripted.Answer(UiMethods.SessionList, new SessionListBody([]));
            }
        });
        string preferences = DisplayPreferences.FileIn(host.DataDirectory);
        Directory.CreateDirectory(Path.GetDirectoryName(preferences)!);
        await File.WriteAllTextAsync(preferences, string.Create(CultureInfo.InvariantCulture, $"theme={theme}\nui.scale={scale}\nwindow=20,20,1280,800,False\n"), Ct);
        // A fresh open, as a person's: both side panels closed (the rig keeps them open for other tests).
        var environment = new Dictionary<string, string>(StringComparer.Ordinal) { ["AG1S_DESKTOP_START_HOUR"] = string.Equals(state, "night", StringComparison.Ordinal) ? "0" : "20", ["AG1S_DESKTOP_PANELS"] = "fresh" };

        await using DesktopApp app = first
            ? await DesktopApp.LaunchUngreetedAsync(host.DataDirectory, unseen: true, environment, Ct)
            : await DesktopApp.LaunchAsync(host.DataDirectory, unseen: true, environment, Ct);
        Element box = await app.ElementAsync("start.box", Ct);
        Element greeting = await app.ElementAsync("start.greeting", Ct);
        if (first)
        {
            await app.ElementAsync("start.points", Ct);
        }

        string name = string.Create(CultureInfo.InvariantCulture, $"{state}-{(string.Equals(theme, nameof(ThemeChoice.Graphite), StringComparison.Ordinal) ? "dark" : "light")}-{scale}");
        WindowCapture capture = WindowCapture.Settled(app.Window.CurrentNativeWindowHandle, TimeSpan.FromMilliseconds(400));
        Directory.CreateDirectory(Root);
        capture.Save(Path.Combine(Root, name + ".png"));
        Assert.Null(Element.Find(app.Uia, app.Window, "details.pane"));
        Assert.DoesNotContain(Element.Visible(app.Uia, app.Window), static element => element.AutomationId.StartsWith("sidebar.session.", StringComparison.Ordinal));

        // The keyboard is in the box as the start opens; the toggle below takes it, as a button a person presses does.
        Assert.True(box.HasKeyboardFocus);

        // Once, the sidebar opened by the title bar's toggle beside the start.
        if (string.Equals(name, "evening-dark-100", StringComparison.Ordinal))
        {
            (await app.ElementAsync("shell.toggle-sidebar", Ct)).Invoke();
            await app.UntilAsync(static visible => visible.Any(static element => element.AutomationId.StartsWith("sidebar.session.", StringComparison.Ordinal)), "the sidebar opened", Ct);
            WindowCapture.Settled(app.Window.CurrentNativeWindowHandle, TimeSpan.FromMilliseconds(400)).Save(Path.Combine(Root, "evening-dark-100-sidebar.png"));
        }

        Assert.Contains(greeting.Name, string.Equals(state, "night", StringComparison.Ordinal) ? Greetings.Night : Greetings.Evening, StringComparer.Ordinal);
        Assert.False(host.WasCalled(UiMethods.SessionCreate));
        Assert.Equal(first, !File.Exists(Greeting.FileIn(host.DataDirectory)));
        Assert.True(capture.Colours > 16, $"The window drew {capture.Colours} colours.");
    }
}
