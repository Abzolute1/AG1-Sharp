using Ag1.Desktop.Presentation.Pages;
using Microsoft.UI.Text;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Documents;

namespace Ag1.Desktop.Views.Settings;

/// <summary>
/// A usage table in one thin frame (Models → Usage and cost): a quiet header naming the figures, then for each line its name (and the
/// provider or the subagents quietly after it) with its cost at the right, and under the name its requests and tokens in columns that
/// line up from row to row, in tabular figures. A session's own requests and its subagents' sit indented under it, without a rule.
/// </summary>
internal static class UsageTable
{
    private const double FigureWidth = 84;
    private const double CostWidth = 132;

    private static readonly string[] Labels = ["Requests", "Fresh input", "Cache read", "Cache write", "Output", "Reasoning"];

    /// <summary>The table of <paramref name="lines"/>, named <paramref name="name"/> for a screen reader.</summary>
    public static Border Make(IEnumerable<UsageLine> lines, string automationId, string name)
    {
        ArgumentNullException.ThrowIfNull(lines);
        var rows = new List<UIElement> { Header() };
        StackPanel? group = null;
        foreach (UsageLine line in lines)
        {
            if (!line.IsPart || group is null)
            {
                group = new StackPanel();
                rows.Add(group);
            }

            group.Children.Add(Row(line));
        }

        Border frame = SettingsParts.Frame(rows);
        AutomationProperties.SetAutomationId(frame, automationId);
        AutomationProperties.SetName(frame, name);
        return frame;
    }

    private static Grid Columns()
    {
        var grid = new Grid { ColumnSpacing = 0 };
        foreach (string _ in Labels)
        {
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(FigureWidth) });
        }

        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(CostWidth) });
        return grid;
    }

    private static Grid Header()
    {
        Grid header = Columns();
        header.Padding = new Thickness(16, 8, 16, 8);
        for (int index = 0; index < Labels.Length; index++)
        {
            Place(header, Small(Labels[index]), 0, index);
        }

        TextBlock cost = Small("Cost");
        cost.HorizontalAlignment = HorizontalAlignment.Right;
        Place(header, cost, 0, Labels.Length + 1);
        AutomationProperties.SetAccessibilityView(header, Microsoft.UI.Xaml.Automation.Peers.AccessibilityView.Raw);
        return header;
    }

    private static Grid Row(UsageLine line)
    {
        Grid row = Columns();
        row.Padding = new Thickness(16, line.IsPart ? 4 : 12, 16, line.IsPart ? 8 : 12);
        row.RowSpacing = 4;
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
        Grid.SetColumnSpan(name, Labels.Length + 1);

        string[] figures = [line.Requests, line.FreshInput, line.CacheRead, line.CacheWrite, line.Output, line.Reasoning];
        for (int index = 0; index < figures.Length; index++)
        {
            var figure = new TextBlock { Text = figures[index], Style = SettingsParts.Style("Ag1SettingsLine") };
            Typography.SetNumeralAlignment(figure, FontNumeralAlignment.Tabular);
            Place(row, figure, 1, index);
        }

        var cost = new StackPanel { HorizontalAlignment = HorizontalAlignment.Right };
        var amount = new TextBlock { Text = line.Cost, Style = SettingsParts.Style(line.IsPart ? "Ag1TextInterface" : "Ag1SettingsName"), HorizontalAlignment = HorizontalAlignment.Right };
        Typography.SetNumeralAlignment(amount, FontNumeralAlignment.Tabular);
        ToolTipService.SetToolTip(amount, UsageFigures.CostSpoken(line.Total));
        cost.Children.Add(amount);
        if (line.CostNote.Length > 0)
        {
            cost.Children.Add(new TextBlock { Text = line.CostNote, Style = SettingsParts.Style("Ag1SettingsLine"), HorizontalAlignment = HorizontalAlignment.Right });
        }

        Place(row, cost, 0, Labels.Length + 1);
        Grid.SetRowSpan(cost, 2);
        AutomationProperties.SetAutomationId(row, line.AutomationId);
        AutomationProperties.SetName(row, line.AccessibleName);
        return row;
    }

    private static TextBlock Small(string words) => new() { Text = words, Style = SettingsParts.Style("Ag1TextHelp"), Foreground = SettingsParts.Brush("Ag1SubtleForegroundBrush"), TextWrapping = TextWrapping.NoWrap };

    private static void Place(Grid grid, FrameworkElement element, int row, int column)
    {
        Grid.SetRow(element, row);
        Grid.SetColumn(element, column);
        grid.Children.Add(element);
    }
}
