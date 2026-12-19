using Ag1.Desktop.UiTests.Support;
using Windows.Win32.UI.Accessibility;

namespace Ag1.Desktop.UiTests.Theme;

/// <summary>
/// The theme setting under UI Automation (P6.4 contract 9; plan revision 70, C3 and C5): a theme chosen in Settings is
/// kept, and the next launch starts with it selected.
/// </summary>
[Collection(SerialTiming.Name)]
public sealed class ThemeChoiceUiTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task A_theme_chosen_in_Settings_is_the_one_selected_at_the_next_launch()
    {
        await using DesktopHost host = await DesktopHost.StartAsync(Ct);
        await using (DesktopApp first = await DesktopApp.LaunchAsync(host.Options.DataDirectory, Ct))
        {
            (await first.ElementAsync("sidebar.settings", Ct)).Invoke();
            (await first.ElementAsync("settings.section.appearance", Ct)).Invoke();
            Element choice = await first.ElementAsync("settings.theme", Ct);
            Assert.Equal("Colour theme: Graphite", choice.Name, StringComparer.Ordinal);
            choice.Invoke();
            Assert.Equal("Graphite", (await first.ElementAsync("settings.theme.graphite", Ct)).Name, StringComparer.Ordinal);
            Assert.Equal("Light", (await first.ElementAsync("settings.theme.light", Ct)).Name, StringComparer.Ordinal);
            Assert.Equal("Follow Windows", (await first.ElementAsync("settings.theme.system", Ct)).Name, StringComparer.Ordinal);
            Element tokyo = await first.ElementAsync("settings.theme.tokyo", Ct);
            var toggle = (IUIAutomationTogglePattern)tokyo.Native.GetCurrentPattern(UIA_PATTERN_ID.UIA_TogglePatternId);
            Assert.NotNull(toggle);
            toggle.Toggle();
            await first.UntilAsync(static elements => elements.Any(static item =>
                string.Equals(item.AutomationId, "settings.theme", StringComparison.Ordinal) &&
                string.Equals(item.Name, "Colour theme: Tokyo", StringComparison.Ordinal)), "Tokyo selected", Ct);
        }

        await using DesktopApp second = await DesktopApp.LaunchAsync(host.Options.DataDirectory, Ct);
        (await second.ElementAsync("sidebar.settings", Ct)).Invoke();
        (await second.ElementAsync("settings.section.appearance", Ct)).Invoke();
        Element kept = await second.ElementAsync("settings.theme", Ct);
        Assert.Equal("Colour theme: Tokyo", kept.Name, StringComparer.Ordinal);
        Assert.StartsWith("theme=Tokyo\n", await File.ReadAllTextAsync(Path.Combine(host.Options.DataDirectory, "desktop", "preferences.txt"), Ct), StringComparison.Ordinal);
    }
}
