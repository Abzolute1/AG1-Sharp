using System.Globalization;
using Ag1.Desktop.UiTests.Support;
using Ag1.Setup.UiTests.Support;
using Windows.Win32;
using Windows.Win32.Foundation;
using Windows.Win32.UI.Accessibility;
using Windows.Win32.UI.WindowsAndMessaging;

namespace Ag1.Setup.UiTests;

/// <summary>Drive a small window through a real sandbox install, with the body scrolled away from its heading.</summary>
[Collection(SetupRig.Name)]
public sealed class SmallScreenTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Theory]
    [InlineData("dark", 1)]
    [InlineData("light", 2)]
    public async Task A_short_display_keeps_the_actions_in_reach_and_starts_each_page_at_the_top(string theme, int scale)
    {
        var look = new Look(theme, scale);
        RigSandbox sandbox = RigSandbox.CreateLong("small-" + look.Name + "-", 200);
        string name = string.Create(CultureInfo.InvariantCulture, $"AG1-SetupSmall-{Environment.ProcessId}-{scale}");
        using var go = new EventWaitHandle(false, EventResetMode.ManualReset, name);
        await using SetupProcess setup = await SetupProcess.LaunchAsync(sandbox, look.Settings(("HOLD", "CopyFiles:120"), ("GO", name)), Ct);
        await setup.PageAsync("Install AG1 Sharp", Ct);

        Assert.True(UiNative.SetWindowPos(setup.Window.CurrentNativeWindowHandle, HWND.Null, 0, 0, 508 * scale, 352 * scale,
            SET_WINDOW_POS_FLAGS.SWP_NOMOVE | SET_WINDOW_POS_FLAGS.SWP_NOACTIVATE | SET_WINDOW_POS_FLAGS.SWP_NOZORDER));
        Element viewer = await setup.ElementAsync("setup.body", Ct);
        var scroll = (IUIAutomationScrollPattern)viewer.Native.GetCurrentPattern(UIA_PATTERN_ID.UIA_ScrollPatternId);
        await setup.Uia.UntilAsync(() => scroll.CurrentVerticallyScrollable ? viewer : null, TimeSpan.FromSeconds(10), "a scrollable compact body", Ct);
        scroll.SetScrollPercent(-1, 100);
        await setup.Uia.UntilAsync(() => scroll.CurrentVerticalScrollPercent >= 99 ? viewer : null, TimeSpan.FromSeconds(10), "the bottom of the welcome", Ct);
        await setup.ElementAsync("setup.data", Ct);
        Element install = await InWindowAsync(setup, "setup.primary");
        install.Invoke();
        try
        {
            await setup.NamedAsync("setup.step.CopyFiles.detail", static text => text.StartsWith("120 of ", StringComparison.Ordinal), Ct);
            await InWindowAsync(setup, "setup.cancel");
            await InWindowAsync(setup, "setup.heading");
        }
        finally
        {
            go.Set();
        }

        await setup.PageAsync("AG1 Sharp is installed", Ct);
        await InWindowAsync(setup, "setup.heading");
        await InWindowAsync(setup, "setup.primary");
        await InWindowAsync(setup, "setup.close");
        Assert.True(File.Exists(Path.Combine(sandbox.InstallDirectory, "ag1s-desktop.exe")));
    }

    [Fact]
    public async Task The_running_apps_warning_and_backup_note_fit_together_at_150_percent_on_a_short_display()
    {
        var look = new Look("light", 1.5);
        RigSandbox sandbox = RigSandbox.CreateLong("short-update-", 200);
        sandbox.InstallEarlier();
        sandbox.Running("ag1s-host.exe (process 4120)", "ag1s-desktop.exe (process 5532)");
        await using SetupProcess setup = await SetupProcess.LaunchAsync(sandbox, look.Settings(), Ct);
        await setup.PageAsync("Update AG1 Sharp", Ct);
        Assert.True(UiNative.SetWindowPos(setup.Window.CurrentNativeWindowHandle, HWND.Null, 0, 0, 1008, 735,
            SET_WINDOW_POS_FLAGS.SWP_NOMOVE | SET_WINDOW_POS_FLAGS.SWP_NOACTIVATE | SET_WINDOW_POS_FLAGS.SWP_NOZORDER));
        Element body = await InWindowAsync(setup, "setup.body");
        var scroll = (IUIAutomationScrollPattern)body.Native.GetCurrentPattern(UIA_PATTERN_ID.UIA_ScrollPatternId);
        await setup.Uia.UntilAsync(() => !scroll.CurrentVerticallyScrollable ? body : null,
            TimeSpan.FromSeconds(10), "both update messages without scrolling", Ct);

        Element running = await InWindowAsync(setup, "setup.running");
        Element backup = await InWindowAsync(setup, "setup.data");
        Element retry = await InWindowAsync(setup, "setup.primary");
        Assert.Contains(@"journal\backups", backup.Name, StringComparison.Ordinal);
        Assert.True(running.Native.CurrentBoundingRectangle.top >= body.Native.CurrentBoundingRectangle.top);
        Assert.True(backup.Native.CurrentBoundingRectangle.bottom <= body.Native.CurrentBoundingRectangle.bottom);
        Assert.True(body.Native.CurrentBoundingRectangle.bottom <= retry.Native.CurrentBoundingRectangle.top);
    }

    private static async Task<Element> InWindowAsync(SetupProcess setup, string id)
    {
        Element element = await setup.ElementAsync(id, Ct);
        RECT outer = setup.Window.CurrentBoundingRectangle;
        RECT box = element.Native.CurrentBoundingRectangle;
        Assert.True(box.right > box.left && box.bottom > box.top && box.left >= outer.left && box.right <= outer.right
            && box.top >= outer.top && box.bottom <= outer.bottom, id + " must fit inside the window.");
        return element;
    }
}
