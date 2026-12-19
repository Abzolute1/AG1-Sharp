using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace Ag1.Desktop.Views.Settings;

/// <summary>Preserves a readable label and one live copy of its control while a window changes width or scale.</summary>
internal static class SettingsLayout
{
    /// <summary>Moves the action under its description when the two no longer fit side by side.</summary>
    public static void Respond(Grid row, FrameworkElement label, FrameworkElement action, double readable = 224)
    {
        row.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        row.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        HorizontalAlignment normal = action.HorizontalAlignment;
        double limit = action.MaxWidth;
        double required = 0;
        bool stacked = false;
        row.SizeChanged += (_, _) => Arrange();
        action.SizeChanged += (_, _) => Arrange();

        void Arrange()
        {
            double space = row.ActualWidth - row.Padding.Left - row.Padding.Right;
            if (space <= 0)
            {
                return;
            }

            // Remember the unconstrained width. A stretched action fills the second row, so using
            // that width for the breakpoint would prevent the two columns returning on a resize.
            if (!stacked)
            {
                required = Math.Max(action.ActualWidth, action.DesiredSize.Width);
            }

            double maximum = Math.Min(limit, space);
            if (action.MaxWidth != maximum)
            {
                action.MaxWidth = maximum;
            }

            bool next = required > 0 && space < readable + row.ColumnSpacing + required;
            if (stacked == next)
            {
                return;
            }

            stacked = next;
            row.RowSpacing = stacked ? 10 : 0;
            Grid.SetColumnSpan(label, stacked ? 2 : 1);
            Grid.SetRow(action, stacked ? 1 : 0);
            Grid.SetColumn(action, stacked ? 0 : 1);
            Grid.SetColumnSpan(action, stacked ? 2 : 1);
            action.HorizontalAlignment = stacked ? HorizontalAlignment.Left : normal;
        }
    }
}
