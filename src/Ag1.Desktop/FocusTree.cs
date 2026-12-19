using Microsoft.UI.Xaml;

namespace Ag1.Desktop;

/// <summary>Determines whether keyboard focus belongs to a given part of the window.</summary>
internal static class FocusTree
{
    internal static bool IsWithin(DependencyObject element, DependencyObject ancestor)
    {
        for (DependencyObject? current = element; current is not null; current = Microsoft.UI.Xaml.Media.VisualTreeHelper.GetParent(current))
        {
            if (ReferenceEquals(current, ancestor))
            {
                return true;
            }
        }

        return false;
    }
}
