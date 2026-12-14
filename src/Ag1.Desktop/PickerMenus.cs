using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;

namespace Ag1.Desktop;

/// <summary>
/// What the composer's menus say when the Host refused a choice (v11, stage C; their rows are <see cref="Menus.MenuRow"/> since
/// stage D): a short note that opens upward from the chip, in the Host's words.
/// </summary>
internal static class PickerMenus
{
    /// <summary>
    /// Says, in a small flyout that opens upward from <paramref name="anchor"/>, that the Host did not take a choice, in its words:
    /// a window that is not the owner's, a closed session, a store that cannot be written.
    /// </summary>
    public static void Refused(FrameworkElement anchor, string heading, string words)
    {
        var panel = new StackPanel { Spacing = 4, MaxWidth = 320 };
        panel.Children.Add(new TextBlock { Text = heading, Style = (Style)Application.Current.Resources["Ag1TextUiMedium"], TextWrapping = TextWrapping.Wrap });
        panel.Children.Add(new TextBlock { Text = words, Style = (Style)Application.Current.Resources["Ag1TextCaption"], TextWrapping = TextWrapping.Wrap, IsTextSelectionEnabled = true });
        AutomationProperties.SetAutomationId(panel, "composer.refused");
        AutomationProperties.SetName(panel, heading + " " + words);
        AutomationProperties.SetLiveSetting(panel, Microsoft.UI.Xaml.Automation.Peers.AutomationLiveSetting.Assertive);
        new Flyout { Content = panel, Placement = FlyoutPlacementMode.TopEdgeAlignedRight, ShouldConstrainToRootBounds = true }.ShowAt(anchor);
    }
}
