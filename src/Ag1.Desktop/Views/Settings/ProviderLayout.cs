using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace Ag1.Desktop.Views.Settings;

/// <summary>Let provider descriptions wrap. Keep actions accessible without squeezing a secret into a sliver.</summary>
internal static class ProviderLayout
{
    public static void Header(Grid row, double width)
    {
        bool stacked = width < 448;
        FrameworkElement details = (FrameworkElement)row.Children[1];
        FrameworkElement actions = (FrameworkElement)row.Children[2];
        Grid.SetColumnSpan(details, stacked ? 2 : 1);
        Grid.SetRow(actions, stacked ? 1 : 0);
        Grid.SetColumn(actions, stacked ? 1 : 2);
        Grid.SetColumnSpan(actions, stacked ? 2 : 1);
        actions.HorizontalAlignment = stacked ? HorizontalAlignment.Left : HorizontalAlignment.Right;
        row.RowSpacing = stacked ? 10 : 0;
    }

    public static void Fields(Grid row, double width)
    {
        bool stacked = width < 408;
        int count = row.ColumnDefinitions.Count;
        int fieldRow = count == 2 ? 3 : 0;
        foreach (FrameworkElement item in row.Children.OfType<FrameworkElement>())
        {
            if (item is TextBox or PasswordBox)
            {
                Grid.SetColumnSpan(item, stacked ? count : 1);
            }
            else if (item is Button button)
            {
                Grid.SetRow(button, stacked ? fieldRow + 1 : fieldRow);
                button.Margin = new Thickness(0, stacked ? 8 : 0, 0, 0);
            }
        }
    }
}
