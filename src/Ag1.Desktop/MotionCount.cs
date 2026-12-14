using System.Globalization;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;

namespace Ag1.Desktop;

/// <summary>
/// How many animations <see cref="Motion"/> started, for a test that set <see cref="Motion.SwitchVariable"/> (plan revision 99,
/// design notes C43): an element that draws nothing, named with the count, in the window's root. A window
/// without the switch has no such element.
/// </summary>
internal static class MotionCount
{
    /// <summary>Adds the count to <paramref name="window"/> when a test asked for it.</summary>
    public static void Attach(Window window)
    {
        ArgumentNullException.ThrowIfNull(window);
        if (!Motion.Counted || window.Content is not Panel root)
        {
            return;
        }

        var count = new TextBlock { Opacity = 0, IsHitTestVisible = false, Width = 1, Height = 1, HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Top };
        AutomationProperties.SetAutomationId(count, "diagnostics.motion");
        Show(count);
        Motion.Started += (_, _) => Show(count);
        root.Children.Add(count);
    }

    private static void Show(TextBlock count) =>
        AutomationProperties.SetName(count, string.Create(CultureInfo.InvariantCulture, $"{Motion.Count} animations started"));
}
