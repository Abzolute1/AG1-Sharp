using Ag1.Desktop.Views.Settings;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;

namespace Ag1.Desktop.Views;

/// <summary>Matches settings rows and finds their rendered controls.</summary>
internal static class SettingsSearch
{
    /// <summary>The buttons of the list, those inside its groups as well.</summary>
    internal static IEnumerable<Button> Rows(Panel panel)
    {
        foreach (UIElement child in panel.Children)
        {
            if (child is Button button)
            {
                yield return button;
            }
            else if (child is Panel inner)
            {
                foreach (Button row in Rows(inner))
                {
                    yield return row;
                }
            }
        }
    }

    internal static FrameworkElement? Find(DependencyObject root, string name)
    {
        for (int index = 0; index < VisualTreeHelper.GetChildrenCount(root); index++)
        {
            DependencyObject child = VisualTreeHelper.GetChild(root, index);
            if (child is FrameworkElement { Tag: string mark } element && string.Equals(mark, SettingsParts.SettingMark + name, StringComparison.Ordinal))
            {
                return element;
            }

            if (child is Border { Child: TextBlock label } heading && string.Equals(label.Text, name, StringComparison.Ordinal) && heading.Style == SettingsParts.Style("Ag1SettingsSection"))
            {
                return heading;
            }

            if (Find(child, name) is { } inner)
            {
                return inner;
            }
        }

        return null;
    }
}
