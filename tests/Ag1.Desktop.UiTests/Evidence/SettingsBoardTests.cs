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
        await app.ElementAsync("models.menu.claude-sonnet-5-5", Ct);
        Keep(app, "providers");
        (await app.ElementAsync("models.add-provider", Ct)).Invoke();
        (await SettingsScroll.RevealAsync(app, "models.provider.openai.add", Ct)).Invoke();
        await SettingsScroll.RevealAsync(app, "secrets.provider.openai.value", Ct);
        Keep(app, "providers-add-key");
        (await SettingsScroll.RevealAsync(app, "models.provider.another.open", Ct)).Invoke();
        await SettingsScroll.RevealAsync(app, "models.provider.address.value", Ct);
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
        await SettingsScroll.RevealAsync(app, "localmodels.download.dl-gemma.pause", Ct);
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

        // A narrow window keeps the navigation icons and drops the search field.
        HWND window = app.Window.CurrentNativeWindowHandle;
        Assert.True(UiNative.SetWindowPos(window, HWND.Null, 0, 0, 720, 900, SET_WINDOW_POS_FLAGS.SWP_NOMOVE | SET_WINDOW_POS_FLAGS.SWP_NOZORDER | SET_WINDOW_POS_FLAGS.SWP_NOSENDCHANGING));
        await NarrowAsync(app);
        Keep(app, "local-models-narrow");
        Assert.True(UiNative.SetWindowPos(window, HWND.Null, 0, 0, 1440, 900, SET_WINDOW_POS_FLAGS.SWP_NOMOVE | SET_WINDOW_POS_FLAGS.SWP_NOZORDER | SET_WINDOW_POS_FLAGS.SWP_NOSENDCHANGING));

        foreach ((string entry, string shown, string name) in new[]
        {
            ("settings.section.appearance", "settings.theme", "appearance"),
            ("settings.section.keyboard", "settings.keyboard", "keyboard"),
            ("settings.section.about", "settings.about.version", "about"),
        })
        {
            (await SettingsScroll.PageAsync(app, entry, Ct)).Invoke();
            await app.ElementAsync(shown, Ct);
            Keep(app, name);
        }
    }

    [Fact]
    public async Task Every_reading_page_has_the_same_frame_and_a_narrow_window_keeps_its_navigation()
    {
        await using DesktopHost host = await OwnerApp.HostAsync(Ct);
        await using DesktopApp app = await LaunchAsync(host);
        HWND window = app.Window.CurrentNativeWindowHandle;
        Assert.True(UiNative.SetWindowPos(window, HWND.Null, 0, 0, 1440, 900, SET_WINDOW_POS_FLAGS.SWP_NOMOVE | SET_WINDOW_POS_FLAGS.SWP_NOZORDER | SET_WINDOW_POS_FLAGS.SWP_NOSENDCHANGING));
        (await app.ElementAsync("sidebar.settings", Ct)).Invoke();

        // The current flat navigation shares one reading column. Usage has a wider table.
        var places = new List<(string Area, int List, int Title, int Right)>();
        foreach ((string row, string heading, string shown, string name) in new[]
        {
            ("settings.section.general", "General", "settings.notifications", "frame-general"),
            ("settings.models", "Models", "models.search", "frame-models"),
            ("settings.section.access", "Access", "settings.mode.standard", "frame-access"),
            ("settings.topic.mcp", "MCP servers", "mcp.tab.installed", "frame-connections"),
            ("settings.section.folders", "Folders and tools", "workspaces.grant", "frame-folders"),
            ("settings.section.appearance", "Appearance", "settings.theme", "frame-appearance"),
            ("settings.section.keyboard", "Keyboard", "settings.keyboard", "frame-keyboard"),
            ("settings.section.about", "About", "settings.about.version", "frame-about"),
        })
        {
            (await SettingsScroll.PageAsync(app, row, Ct)).Invoke();
            await app.ElementAsync(shown, Ct);
            await ScrollAsync(app, 0);
            Windows.Win32.Foundation.RECT first = (await app.ElementAsync(row, Ct)).Native.CurrentBoundingRectangle;
            Element pageTitle = await app.ElementAsync("settings.title", Ct);
            Assert.Equal(heading, pageTitle.Name);
            Windows.Win32.Foundation.RECT title = pageTitle.Native.CurrentBoundingRectangle;
            places.Add((name, first.left, title.left, title.right));
            Keep(app, name);
        }

        string seen = string.Join("; ", places.Select(static place => $"{place.Area} list {place.List} title {place.Title}"));
        Assert.True(places.All(place => place.List == places[0].List && place.Title == places[0].Title), "The frame moved between areas: " + seen);
        await File.WriteAllTextAsync(Path.Combine(Captures, "frame-x.txt"), seen + Environment.NewLine, Ct);

        // Windows can omit the scroll peer when every page fits. Compare the same
        // named navigation button before and after the resize, regardless of DPI.
        Windows.Win32.Foundation.RECT wide = (await SettingsScroll.PageAsync(app, "settings.models", Ct)).Native.CurrentBoundingRectangle;
        Assert.True(UiNative.SetWindowPos(window, HWND.Null, 0, 0, 720, 900, SET_WINDOW_POS_FLAGS.SWP_NOMOVE | SET_WINDOW_POS_FLAGS.SWP_NOZORDER | SET_WINDOW_POS_FLAGS.SWP_NOSENDCHANGING));
        await NarrowAsync(app);
        Element models = await SettingsScroll.PageAsync(app, "settings.models", Ct);
        Windows.Win32.Foundation.RECT narrow = models.Native.CurrentBoundingRectangle;
        Assert.InRange(narrow.right - narrow.left, 1, wide.right - wide.left - 1);
        models.Invoke();
        await app.ElementAsync("models.search", Ct);
        Keep(app, "navigation-narrow");
        Assert.True(UiNative.SetWindowPos(window, HWND.Null, 0, 0, 1440, 900, SET_WINDOW_POS_FLAGS.SWP_NOMOVE | SET_WINDOW_POS_FLAGS.SWP_NOZORDER | SET_WINDOW_POS_FLAGS.SWP_NOSENDCHANGING));
        await app.ElementAsync("settings.search", Ct);
    }

    private static async Task NarrowAsync(DesktopApp app)
    {
        await app.UntilAsync(static visible =>
            !visible.Any(static element => string.Equals(element.AutomationId, "settings.search", StringComparison.Ordinal))
            && visible.Any(static element => element is { AutomationId: "settings.models", Name: "Models" }),
            "named navigation icons in a narrow window", Ct);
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
