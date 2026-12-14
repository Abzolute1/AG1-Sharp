using Ag1.Desktop.UiTests.Support;
using Ag1.Testing;
using Windows.Win32;
using Windows.Win32.Foundation;
using Windows.Win32.UI.Accessibility;
using Windows.Win32.UI.WindowsAndMessaging;

namespace Ag1.Desktop.UiTests.Evidence;

/// <summary>
/// Settings as the boards Settings-v11 and LocalModels-v11 draw it (the depth research of 2026-12-03), drawn by the real app as the
/// owner, unseen, against its own Host, with each Host-backed page fed the scripted data of a debug build's <c>AG1S_DESKTOP_SAMPLES</c>
/// so that every state is shown without a key, a model file or a download. Nothing types or presses a key. The captures are kept in
/// <c>artifacts/ui/settings-v11</c>, to be compared by eye with the boards.
/// </summary>
[Collection(SerialTiming.Name)]
public sealed class SettingsBoardTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static string Captures => Path.Combine(RepositoryPaths.Root, "artifacts", "ui", "settings-v11");

    private static Dictionary<string, string> Samples => new(StringComparer.Ordinal) { ["AG1S_DESKTOP_SAMPLES"] = "1" };

    [Fact]
    public async Task The_gallery_shows_every_control_in_every_state()
    {
        await using DesktopHost host = await OwnerApp.HostAsync(Ct);
        await using DesktopApp app = await LaunchAsync(host);

        (await app.ElementAsync("sidebar.settings", Ct)).Invoke();
        (await app.ElementAsync("settings.section.gallery", Ct)).Invoke();
        await app.ElementAsync("gallery.secondary.Normal", Ct);
        Keep(app, "gallery");
        await ScrollAsync(app, 86);
        Keep(app, "gallery-segments");
        await ScrollAsync(app, 100);
        Keep(app, "gallery-lower");
    }

    [Fact]
    public async Task Every_topic_of_Settings_is_drawn_as_the_boards_draw_it()
    {
        await using DesktopHost host = await OwnerApp.HostAsync(Ct);
        await using DesktopApp app = await LaunchAsync(host);
        (await app.ElementAsync("sidebar.settings", Ct)).Invoke();
        await app.ElementAsync("settings.notifications", Ct);
        Keep(app, "general");

        // Models → Providers: Anthropic connected; OpenAI's key field opened in place, as on the board; the other providers.
        (await app.ElementAsync("settings.models", Ct)).Invoke();
        await app.ElementAsync("models.provider.anthropic", Ct);
        Keep(app, "providers");
        (await app.ElementAsync("models.provider.openai.add", Ct)).Invoke();
        await app.ElementAsync("secrets.provider.openai.value", Ct);
        Keep(app, "providers-add-key");
        (await app.ElementAsync("models.provider.another.open", Ct)).Invoke();
        await ScrollAsync(app, 100);
        await app.ElementAsync("models.provider.address.value", Ct);
        Keep(app, "providers-another");

        // Models → Local models: the library, a model opened in place, all its settings, the recommended downloads, the live download.
        await ScrollAsync(app, 0);
        (await app.ElementAsync("settings.topic.local", Ct)).Invoke();
        await app.ElementAsync("localmodels.model.qwen36-35b", Ct);
        Keep(app, "local-models");
        (await app.ElementAsync("localmodels.model.qwen36-35b", Ct)).Invoke();
        await app.ElementAsync("localmodels.setting.contextLength", Ct);
        Keep(app, "local-models-open");
        (await app.ElementAsync("localmodels.model.qwen36-35b.all", Ct)).Invoke();
        await ScrollAsync(app, 50);
        Keep(app, "local-models-all-settings");
        await ScrollAsync(app, 0);
        (await app.ElementAsync("localmodels.model.qwen36-35b", Ct)).Invoke();
        await ScrollAsync(app, 100);
        await app.ElementAsync("localmodels.download.dl-gemma.pause", Ct);
        Keep(app, "local-models-downloading");
        await ScrollAsync(app, 0);
        (await app.ElementAsync("localmodels.download", Ct)).Invoke();
        try
        {
            await app.ElementAsync("localmodels.catalog", Ct);
        }
        catch (Exception failed) when (failed is NullReferenceException or System.Runtime.InteropServices.COMException)
        {
            string log = Path.Combine(host.Options.DataDirectory, "desktop", "errors.log");
            Assert.Fail(File.Exists(log) ? await File.ReadAllTextAsync(log, Ct) : "no errors.log");
        }

        Keep(app, "local-models-download");

        // A narrow window: the left list folds into a menu above the title.
        HWND window = app.Window.CurrentNativeWindowHandle;
        Assert.True(UiNative.SetWindowPos(window, HWND.Null, 0, 0, 720, 900, SET_WINDOW_POS_FLAGS.SWP_NOMOVE | SET_WINDOW_POS_FLAGS.SWP_NOZORDER));
        await app.ElementAsync("settings.topics", Ct);
        Keep(app, "local-models-narrow");
        Assert.True(UiNative.SetWindowPos(window, HWND.Null, 0, 0, 1440, 900, SET_WINDOW_POS_FLAGS.SWP_NOMOVE | SET_WINDOW_POS_FLAGS.SWP_NOZORDER));

        foreach ((string entry, string shown, string name) in new[]
        {
            ("settings.section.appearance", "settings.theme.graphite", "appearance"),
            ("settings.section.keyboard", "settings.keyboard", "keyboard"),
            ("settings.section.about", "settings.about.version", "about"),
        })
        {
            (await app.ElementAsync(entry, Ct)).Invoke();
            await app.ElementAsync(shown, Ct);
            Keep(app, name);
        }
    }

    [Fact]
    public async Task Every_area_has_the_same_frame_and_a_narrow_tab_row_folds_into_More()
    {
        await using DesktopHost host = await OwnerApp.HostAsync(Ct);
        await using DesktopApp app = await LaunchAsync(host);
        HWND window = app.Window.CurrentNativeWindowHandle;
        Assert.True(UiNative.SetWindowPos(window, HWND.Null, 0, 0, 1440, 900, SET_WINDOW_POS_FLAGS.SWP_NOMOVE | SET_WINDOW_POS_FLAGS.SWP_NOZORDER));
        (await app.ElementAsync("sidebar.settings", Ct)).Invoke();

        // Each area's tab, the first row of its left list (an area of one lists its own name), and what shows once it is read.
        var places = new List<(string Area, int List, int Title, int Right)>();
        foreach ((string tab, string row, string shown, string name) in new[]
        {
            ("settings.section.general", "settings.topic.settings", "settings.notifications", "frame-general"),
            ("settings.models", "settings.topic.providers", "models.provider.anthropic", "frame-models"),
            ("settings.section.access", "settings.topic.access", "settings.mode", "frame-access"),
            ("settings.section.connections", "settings.topic.mcp", "settings.topic.mcp", "frame-connections"),
            ("settings.section.folders", "settings.topic.workspaces", "settings.topic.workspaces", "frame-folders"),
            ("settings.section.appearance", "settings.topic.appearance", "settings.theme.graphite", "frame-appearance"),
            ("settings.section.keyboard", "settings.topic.keyboard", "settings.keyboard", "frame-keyboard"),
            ("settings.section.about", "settings.topic.about", "settings.about.version", "frame-about"),
        })
        {
            (await app.ElementAsync(tab, Ct)).Invoke();
            await app.ElementAsync(shown, Ct);
            Windows.Win32.Foundation.RECT first = (await app.ElementAsync(row, Ct)).Native.CurrentBoundingRectangle;
            Windows.Win32.Foundation.RECT title = (await app.ElementAsync("settings.title", Ct)).Native.CurrentBoundingRectangle;
            places.Add((name, first.left, title.left, title.right));
            Keep(app, name);
        }

        string seen = string.Join("; ", places.Select(static place => $"{place.Area} list {place.List} title {place.Title}"));
        Assert.True(places.All(place => place.List == places[0].List && place.Title == places[0].Title), "The frame moved between areas: " + seen);
        await File.WriteAllTextAsync(Path.Combine(Captures, "frame-x.txt"), seen + Environment.NewLine, Ct);

        // A narrow window: the list folds into a menu, the areas that do not fit fold into More, the shown one's underline under it.
        Assert.True(UiNative.SetWindowPos(window, HWND.Null, 0, 0, 720, 900, SET_WINDOW_POS_FLAGS.SWP_NOMOVE | SET_WINDOW_POS_FLAGS.SWP_NOZORDER));
        await app.ElementAsync("settings.section.more", Ct);
        await app.ElementAsync("settings.topics", Ct);
        Keep(app, "tabs-narrow");
        Assert.True(UiNative.SetWindowPos(window, HWND.Null, 0, 0, 1440, 900, SET_WINDOW_POS_FLAGS.SWP_NOMOVE | SET_WINDOW_POS_FLAGS.SWP_NOZORDER));
    }

    private static async Task<DesktopApp> LaunchAsync(DesktopHost host)
    {
        DesktopApp app = await DesktopApp.LaunchAsync(host.Options.DataDirectory, unseen: true, Samples, Ct);
        try
        {
            await app.UntilAsync(static visible => visible.Any(static element => string.Equals(element.AutomationId, "shell.host-status", StringComparison.Ordinal) && element.Name.EndsWith(", owner", StringComparison.Ordinal)), "the owner role", Ct);
            return app;
        }
        catch
        {
            await app.DisposeAsync();
            throw;
        }
    }

    /// <summary>Scrolls the Settings column to <paramref name="percent"/> of its height, as a person would, and waits until it is there.</summary>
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
        WindowCapture capture = WindowCapture.Settled(app.Window.CurrentNativeWindowHandle, TimeSpan.FromMilliseconds(400));
        Directory.CreateDirectory(Captures);
        capture.Save(Path.Combine(Captures, name + ".png"));
        Assert.True(capture.Colours > 16, $"The window drew {capture.Colours} colours.");
    }
}
