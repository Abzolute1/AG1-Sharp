using Ag1.Desktop.Presentation.Pages;
using Microsoft.UI.Text;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Documents;

namespace Ag1.Desktop.Views.Settings;

/// <summary>Aligned columns on wide pages. When they won't fit, each row labels its own figures.</summary>
internal static class UsageTable
{
    private const double Wide = 680;
    private const double CostWidth = 144;

    private static readonly string[] Labels = ["Requests", "Fresh input", "Cache read", "Cache write", "Output", "Reasoning"];

    /// <summary>The table of <paramref name="lines"/>, named <paramref name="name"/> for a screen reader.</summary>
    public static Border Make(IEnumerable<UsageLine> lines, string automationId, string name)
    {
        ArgumentNullException.ThrowIfNull(lines);
        var rows = new List<UIElement>();
        Grid header = Header();
        StackPanel? group = null;
        foreach (UsageLine line in lines)
        {
            if (!line.IsPart || group is null)
            {
                group = new StackPanel();
                if (rows.Count == 0)
                {
                    group.Children.Add(header);
                }

                rows.Add(group);
            }

            group.Children.Add(Row(line));
        }

        Border frame = SettingsParts.Frame(rows);
        frame.SizeChanged += (_, args) => header.Visibility = args.NewSize.Width < Wide ? Visibility.Collapsed : Visibility.Visible;
        AutomationProperties.SetAutomationId(frame, automationId);
        AutomationProperties.SetName(frame, name);
        return frame;
    }

    private static Grid Header()
    {
        var header = new Grid { Padding = new Thickness(0, 10, 0, 0) };
        for (int index = 0; index < Labels.Length; index++)
        {
            header.ColumnDefinitions.Add(new ColumnDefinition());
            Place(header, Small(Labels[index]), 0, index);
        }

        header.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(CostWidth) });
        TextBlock cost = Small("Cost");
        cost.HorizontalAlignment = HorizontalAlignment.Right;
        Place(header, cost, 0, Labels.Length);
        AutomationProperties.SetAccessibilityView(header, Microsoft.UI.Xaml.Automation.Peers.AccessibilityView.Raw);
        return header;
    }

    private static Grid Row(UsageLine line)
    {
        var row = new Grid { Padding = new Thickness(0, line.IsPart ? 4 : 12, 0, line.IsPart ? 8 : 12), RowSpacing = 4 };
        row.ColumnDefinitions.Add(new ColumnDefinition());
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        row.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        row.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

        var name = new TextBlock { Style = SettingsParts.Style(line.IsPart ? "Ag1TextInterface" : "Ag1SettingsName"), TextTrimming = TextTrimming.CharacterEllipsis, TextWrapping = TextWrapping.NoWrap, Margin = new Thickness(line.IsPart ? 16 : 0, 0, 0, 0) };
        SettingsParts.Dotted(name, [line.Name]);
        if (line.Detail.Length > 0)
        {
            name.Inlines.Add(new Run { Text = "  " + line.Detail, FontFamily = (Microsoft.UI.Xaml.Media.FontFamily)Application.Current.Resources["Ag1InterfaceFont"], FontWeight = FontWeights.Normal, Foreground = SettingsParts.Brush("Ag1SubtleForegroundBrush") });
        }

        ToolTipService.SetToolTip(name, line.Tip);
        Place(row, name, 0, 0);
        var cost = new StackPanel { HorizontalAlignment = HorizontalAlignment.Right };
        var amount = new TextBlock { Text = line.Cost, Style = SettingsParts.Style(line.IsPart ? "Ag1TextInterface" : "Ag1SettingsName"), HorizontalAlignment = HorizontalAlignment.Right };
        Typography.SetNumeralAlignment(amount, FontNumeralAlignment.Tabular);
        ToolTipService.SetToolTip(amount, UsageFigures.CostSpoken(line.Total));
        cost.Children.Add(amount);
        if (line.CostNote.Length > 0)
        {
            cost.Children.Add(new TextBlock { Text = line.CostNote, Style = SettingsParts.Style("Ag1SettingsLine"), HorizontalAlignment = HorizontalAlignment.Right });
        }

        cost.MaxWidth = CostWidth;
        Place(row, cost, 0, 1);
        var metrics = new Grid { RowSpacing = 10 };
        string[] figures = [line.Requests, line.FreshInput, line.CacheRead, line.CacheWrite, line.Output, line.Reasoning];
        for (int index = 0; index < figures.Length; index++)
        {
            var cell = new StackPanel { Spacing = 2 };
            cell.Children.Add(Small(Labels[index]));
            var figure = new TextBlock { Text = figures[index], Style = SettingsParts.Style("Ag1SettingsLine") };
            Typography.SetNumeralAlignment(figure, FontNumeralAlignment.Tabular);
            cell.Children.Add(figure);
            metrics.Children.Add(cell);
        }

        Grid.SetColumnSpan(metrics, 2);
        Place(row, metrics, 1, 0);
        Arrange(metrics, summary: false);
        AutomationProperties.SetAutomationId(row, line.AutomationId);
        AutomationProperties.SetName(row, line.AccessibleName);
        return row;
    }

    /// <summary>Use one row of six when it fits, then two rows of three or three rows of two.</summary>
    internal static void Arrange(Grid metrics, bool summary)
    {
        int columns = 0;
        metrics.SizeChanged += (_, args) => Layout(args.NewSize.Width);
        Layout(Wide);

        void Layout(double width)
        {
            int next = width >= Wide ? 6 : width >= 360 ? 3 : width >= 210 ? 2 : 1;
            if (next == columns)
            {
                return;
            }

            columns = next;
            bool aligned = !summary && columns == 6;
            metrics.Padding = new Thickness(0, summary ? 14 : 0, aligned ? CostWidth : 0, summary ? 14 : 0);
            metrics.ColumnDefinitions.Clear();
            metrics.RowDefinitions.Clear();
            for (int i = 0; i < columns; i++)
            {
                metrics.ColumnDefinitions.Add(new ColumnDefinition());
            }

            for (int i = 0; i < metrics.Children.Count; i++)
            {
                if (i % columns == 0)
                {
                    metrics.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
                }

                var cell = (StackPanel)metrics.Children[i];
                Grid.SetColumn(cell, i % columns);
                Grid.SetRow(cell, i / columns);
                cell.Children[0].Visibility = aligned ? Visibility.Collapsed : Visibility.Visible;
            }
        }
    }

    private static TextBlock Small(string words) => new() { Text = words, Style = SettingsParts.Style("Ag1TextHelp"), Foreground = SettingsParts.Brush("Ag1SubtleForegroundBrush"), TextWrapping = TextWrapping.Wrap };


    private static void Place(Grid grid, FrameworkElement element, int row, int column)
    {
        Grid.SetRow(element, row);
        Grid.SetColumn(element, column);
        grid.Children.Add(element);
    }
}
