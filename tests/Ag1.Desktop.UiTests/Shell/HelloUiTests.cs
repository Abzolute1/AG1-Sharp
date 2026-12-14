using Ag1.Desktop.UiTests.Support;

namespace Ag1.Desktop.UiTests.Shell;

/// <summary>
/// The Settings page's Windows Hello switch under UI Automation against a real Host (P6.4 contract 6; plan revision 92,
/// design notes C36). It starts off, as the policy does; it can be turned on exactly when its words say
/// Windows Hello can be asked on this PC (a test process cannot ask Windows that itself: the call fails outside an app). Turning it on goes through the
/// approval dialog, so this test only reads: the dialog's Windows Hello path is the view models' and the owner's hand check.
/// </summary>
[Collection(SerialTiming.Name)]
public sealed class HelloUiTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task The_switch_starts_off_and_can_be_turned_on_only_where_Windows_Hello_can_be_asked()
    {
        await using DesktopHost host = await DesktopHost.StartAsync(Ct);

        // Seen: only a window a person can see connects as the owner, and only the owner may change the policy.
        await using DesktopApp app = await DesktopApp.LaunchAsync(host.Options.DataDirectory, unseen: false, Ct);
        await app.UntilAsync(static visible => visible.Any(static element => string.Equals(element.AutomationId, "shell.host-status", StringComparison.Ordinal) && element.Name.EndsWith(", owner", StringComparison.Ordinal)), "the owner role", Ct);
        (await app.ElementAsync("sidebar.settings", Ct)).Invoke();

        // The words follow the window's own check, made as Settings opens.
        IReadOnlyList<Element> shown = await app.UntilAsync(
            static visible => visible.Any(static element => string.Equals(element.AutomationId, "settings.hello.words", StringComparison.Ordinal) && element.Name.Length > 0)
                && visible.Any(static element => string.Equals(element.AutomationId, "settings.hello", StringComparison.Ordinal)),
            "the switch and its words",
            Ct);
        string words = shown.First(static element => string.Equals(element.AutomationId, "settings.hello.words", StringComparison.Ordinal)).Name;
        Element toggle = shown.First(static element => string.Equals(element.AutomationId, "settings.hello", StringComparison.Ordinal));
        bool available = words.StartsWith("When on, approving an action outside containment", StringComparison.Ordinal);

        Assert.True(available || words.StartsWith("Windows Hello is not set up on this PC", StringComparison.Ordinal), words);
        Assert.Equal(available, toggle.Enabled);
        Assert.StartsWith("Windows Hello: ask for it before actions outside containment", toggle.Name, StringComparison.Ordinal);
        Assert.Equal(Windows.Win32.UI.Accessibility.ToggleState.ToggleState_Off, ((Windows.Win32.UI.Accessibility.IUIAutomationTogglePattern)toggle.Native.GetCurrentPattern(Windows.Win32.UI.Accessibility.UIA_PATTERN_ID.UIA_TogglePatternId)).CurrentToggleState);
    }
}
