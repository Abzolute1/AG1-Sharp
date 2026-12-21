using System.Globalization;
using Ag1.Desktop.UiTests.Support;
using Ag1.Testing;
using Windows.Win32.UI.Accessibility;

namespace Ag1.Desktop.UiTests.Evidence;

/// <summary>
/// Models → Backends and Models → Usage and cost, drawn by the real app as the owner, unseen, against its own Host, each page fed the
/// scripted data of a debug build's <c>AG1S_DESKTOP_SAMPLES</c>: the backends side by side, one opened in place, a removal asked
/// first, the llama.cpp plan and the live download; the usage of today and of the week, its tables and the spend limits. Nothing types
/// or presses a key. The captures are kept in <c>artifacts/ui/settings-v11</c>, to be compared by eye with the boards.
/// </summary>
[Collection(SerialTiming.Name)]
public sealed class SettingsBackendsUsageBoardTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static string Captures => Path.Combine(RepositoryPaths.Root, "artifacts", "ui", "settings-v11");

    private static Dictionary<string, string> Samples => new(StringComparer.Ordinal) { ["AG1S_DESKTOP_SAMPLES"] = "1" };

    [Fact]
    public async Task Backends_and_usage_are_drawn_as_the_boards_draw_settings()
    {
        await using DesktopHost host = await OwnerApp.HostAsync(Ct);
        await using DesktopApp app = await LaunchAsync(host);
        (await app.ElementAsync("sidebar.settings", Ct)).Invoke();
        (await app.ElementAsync("settings.models", Ct)).Invoke();
        await app.ElementAsync("models.menu.claude-sonnet-5-5", Ct);

        // Models → Backends: side by side; the owner's build opened in place; its removal asked first; the plan; the live download.
        (await app.ElementAsync("settings.topic.local", Ct)).Invoke();
        await SettingsScroll.RevealAsync(app, "backends.backend.b12606", Ct);
        Keep(app, "backends");
        (await SettingsScroll.RevealAsync(app, "backends.backend.tuned", Ct)).Invoke();
        await SettingsScroll.RevealAsync(app, "backends.backend.tuned.name", Ct);
        Keep(app, "backends-open");
        (await SettingsScroll.RevealAsync(app, "backends.backend.tuned.remove", Ct)).Invoke();
        await SettingsScroll.RevealAsync(app, "backends.backend.tuned.keep", Ct);
        await ScrollAsync(app, 100);
        Keep(app, "backends-remove-asks");
        (await SettingsScroll.RevealAsync(app, "backends.backend.tuned.keep", Ct)).Invoke();
        await ScrollAsync(app, 100);
        await SettingsScroll.RevealAsync(app, "localmodels.download.dl-llama.pause", Ct);
        Keep(app, "backends-downloading");
        await ScrollAsync(app, 0);
        (await SettingsScroll.RevealAsync(app, "backends.backend.tuned", Ct)).Invoke();
        (await SettingsScroll.RevealAsync(app, "backends.download", Ct)).Invoke();
        await SettingsScroll.RevealAsync(app, "backends.plan.build", Ct);
        Keep(app, "backends-download-plan");
        (await SettingsScroll.RevealAsync(app, "backends.plan.latest", Ct)).Select();
        await app.UntilAsync(static visible => visible.Any(static element => string.Equals(element.AutomationId, "backends.plan.build", StringComparison.Ordinal) && element.Name.Contains("b12688", StringComparison.Ordinal)), "the newest build's plan", Ct);
        Keep(app, "backends-download-newest");

        // Models → Usage and cost: today, its tables, the spend limits; then the week.
        (await app.ElementAsync("settings.topic.usage", Ct)).Invoke();
        await app.ElementAsync("usage.cost", Ct);
        Keep(app, "usage");
        (await app.ElementAsync("usage.how", Ct)).Invoke();
        await app.UntilAsync(static visible => visible.Any(static element => string.Equals(element.AutomationId, "usage.how", StringComparison.Ordinal) && element.Name.EndsWith(", open", StringComparison.Ordinal)), "How this is counted, open", Ct);
        Keep(app, "usage-how");
        await ScrollAsync(app, 60);
        Keep(app, "usage-sessions");
        await ScrollAsync(app, 100);
        await SettingsScroll.RevealAsync(app, "usage.limit.day", Ct);
        Keep(app, "usage-limits");
        await ScrollAsync(app, 0);
        DateOnly selected = Today();
        (await app.ElementAsync("usage.period.week", Ct)).Select();
        await app.UntilAsync(visible => visible.Any(element => string.Equals(element.AutomationId, "usage.days", StringComparison.Ordinal) && IsWeek(element.Name, selected)), "the local week starting Monday", Ct);
        await app.ElementAsync("usage.cost", Ct);
        Keep(app, "usage-week");
    }

    private static DateOnly Today() => DateOnly.FromDateTime(TimeProvider.System.GetLocalNow().DateTime);

    private static bool IsWeek(string name, DateOnly selected)
    {
        // Midnight can fall between selecting the week and reading the new label.
        DateOnly observed = Today();
        return string.Equals(name, WeekCaption(selected), StringComparison.Ordinal)
            || (observed != selected && string.Equals(name, WeekCaption(observed), StringComparison.Ordinal));
    }

    private static string WeekCaption(DateOnly date)
    {
        DateOnly monday = date;
        while (monday.DayOfWeek != DayOfWeek.Monday)
        {
            monday = monday.AddDays(-1);
        }

        string prefix = date == monday ? "This week began today, Monday " : "Since Monday, ";
        return prefix + monday.ToString("d MMMM", CultureInfo.InvariantCulture);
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
