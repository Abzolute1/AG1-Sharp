using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace Ag1.Desktop.Views.Settings;

/// <summary>Preserves a readable label and one live copy of its control while a window changes width or scale.</summary>
internal static class SettingsLayout
{
    /// <summary>Give a long selectable value a full line below its label on narrower screens.</summary>
    public static void Fact(Grid row, TextBlock label, TextBlock value)
    {
        row.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        row.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        row.SizeChanged += (_, args) =>
        {
            bool stacked = args.NewSize.Width < 464;
            row.RowSpacing = stacked ? 4 : 0;
            row.ColumnDefinitions[0].Width = new GridLength(stacked ? 0 : 160);
            Grid.SetColumnSpan(label, stacked ? 2 : 1);
            Grid.SetRow(value, stacked ? 1 : 0);
            Grid.SetColumn(value, stacked ? 0 : 1);
            Grid.SetColumnSpan(value, stacked ? 2 : 1);
        };
    }

    /// <summary>Keep the selected row completely visible when moving between full and compact navigation.</summary>
    public static void KeepVisible(ScrollViewer scroll, FrameworkElement row)
    {
        double height = scroll.ViewportHeight;
        if (height <= 0 || row.ActualHeight <= 0 || scroll.ScrollableHeight <= 0)
        {
            return;
        }

        double top = row.TransformToVisual(scroll).TransformPoint(default).Y;
        double bottom = top + row.ActualHeight;
        double edge = Math.Min(6, Math.Max(0, (height - row.ActualHeight) / 2));
        double shift = top < edge ? top - edge : Math.Max(0, bottom + edge - height);
        if (Math.Abs(shift) > 0.5)
        {
            _ = scroll.ChangeView(null, Math.Clamp(scroll.VerticalOffset + shift, 0, scroll.ScrollableHeight), null, disableAnimation: true);
        }
    }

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

    /// <summary>The arrow keys move along the segments, as in any segmented choice.</summary>
    internal static void OnSegmentKey(object sender, Microsoft.UI.Xaml.Input.KeyRoutedEventArgs args)
    {
        int step = args.Key switch
        {
            Windows.System.VirtualKey.Left or Windows.System.VirtualKey.Up => -1,
            Windows.System.VirtualKey.Right or Windows.System.VirtualKey.Down => 1,
            _ => 0,
        };
        if (sender is not RadioButton { Parent: Panel group } current)
        {
            return;
        }

        int at = group.Children.IndexOf(current) + step;
        if (step == 0 || at < 0 || at >= group.Children.Count)
        {
            return;
        }

        args.Handled = true;
        var next = (RadioButton)group.Children[at];
        _ = next.Focus(FocusState.Keyboard);
        next.IsChecked = true;
    }
}
