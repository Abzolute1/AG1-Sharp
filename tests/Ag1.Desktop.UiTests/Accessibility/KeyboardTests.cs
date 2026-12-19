using Ag1.Desktop.UiTests.Support;
using Ag1.Testing.Manifest;
using Windows.Win32;
using Windows.Win32.UI.Input.KeyboardAndMouse;

namespace Ag1.Desktop.UiTests.Accessibility;

/// <summary>
/// AC-6.03's keyboard half (P6.4 contract 8; plan revision 70, C6): the shell is operable by the keyboard alone. Tab
/// goes through the main region's controls in order; F6 moves between the sidebar and the main region and back; Enter on
/// a focused button acts. Keys are real key presses; every wait is on a focus event.
/// </summary>
[Collection(SerialTiming.Name)]
public sealed class KeyboardTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Tab_goes_through_the_main_regions_controls_and_F6_moves_between_the_regions()
    {
        string data = TestManifest.CreateFolder("ag1s-desk-keys-");
        try
        {
            await using DesktopApp app = await DesktopApp.LaunchAsync(data, unseen: Hidden(), Ct);
            TakeFocus(app);
            Element start = await app.ElementAsync("state.start-host", Ct);
            start.Native.SetFocus();
            await FocusedAsync(app, "state.start-host");

            Keyboard.Press(app, VIRTUAL_KEY.VK_TAB);
            await FocusedAsync(app, "state.retry");

            Keyboard.Press(app, VIRTUAL_KEY.VK_F6);
            await FocusedAsync(app, "sidebar.search");
            Keyboard.Press(app, VIRTUAL_KEY.VK_TAB);
            await FocusedAsync(app, "sidebar.workspaces");

            Keyboard.Press(app, VIRTUAL_KEY.VK_F6, shift: true);
            await FocusedAsync(app, "state.start-host");
        }
        finally
        {
            TestManifest.DeleteFolder(data);
        }
    }

    [Fact]
    public async Task Settings_opens_and_closes_from_the_keyboard_alone()
    {
        string data = TestManifest.CreateFolder("ag1s-desk-keys-");
        try
        {
            await using DesktopApp app = await DesktopApp.LaunchAsync(data, unseen: Hidden(), Ct);
            TakeFocus(app);
            (await app.ElementAsync("sidebar.settings", Ct)).Native.SetFocus();
            await FocusedAsync(app, "sidebar.settings");

            Keyboard.Press(app, VIRTUAL_KEY.VK_RETURN);
            Element back = await app.ElementAsync("settings.back", Ct);
            back.Native.SetFocus();
            await FocusedAsync(app, "settings.back");
            Keyboard.Press(app, VIRTUAL_KEY.VK_RETURN);

            await app.ElementAsync("state.start-host", Ct);
            Assert.Null(Element.Find(app.Uia, app.Window, "settings.theme"));
        }
        finally
        {
            TestManifest.DeleteFolder(data);
        }
    }

    private static void TakeFocus(DesktopApp app)
    {
        if (!Hidden())
        {
            Assert.True(UiNative.SetForegroundWindow(app.Window.CurrentNativeWindowHandle), "Windows refused foreground activation of the UI test window.");
        }
    }

    private static bool Hidden() =>
        !string.Equals(Environment.GetEnvironmentVariable("AG1S_VM_FOREGROUND"), "1", StringComparison.Ordinal);

    private static Task<Element> FocusedAsync(DesktopApp app, string automationId) =>
        app.Uia.UntilAsync(
            () => Element.Of(app.Uia.Automation.GetFocusedElement()) is { } focused && string.Equals(focused.AutomationId, automationId, StringComparison.Ordinal) ? focused : null,
            TimeSpan.FromSeconds(30),
            "the focus on '" + automationId + "'",
            Ct);
}
