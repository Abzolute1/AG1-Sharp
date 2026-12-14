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
            Element tokyo = await first.ElementAsync("settings.theme.tokyo", Ct);
            Assert.True(IsSelected(await first.ElementAsync("settings.theme.graphite", Ct)));

            tokyo.Select();

            await first.Uia.UntilAsync(() => IsSelected(tokyo) ? tokyo : null, TimeSpan.FromSeconds(30), "Tokyo selected", Ct);
        }

        await using DesktopApp second = await DesktopApp.LaunchAsync(host.Options.DataDirectory, Ct);
        (await second.ElementAsync("sidebar.settings", Ct)).Invoke();
        (await second.ElementAsync("settings.section.appearance", Ct)).Invoke();
        Element kept = await second.ElementAsync("settings.theme.tokyo", Ct);

        Assert.True(IsSelected(kept));
        Assert.False(IsSelected(await second.ElementAsync("settings.theme.graphite", Ct)));
        Assert.StartsWith("theme=Tokyo\n", await File.ReadAllTextAsync(Path.Combine(host.Options.DataDirectory, "desktop", "preferences.txt"), Ct), StringComparison.Ordinal);
    }

    private static bool IsSelected(Element element) =>
        ((IUIAutomationSelectionItemPattern)element.Native.GetCurrentPattern(UIA_PATTERN_ID.UIA_SelectionItemPatternId)).CurrentIsSelected;
}
