using Ag1.Desktop.Presentation.Pages;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;

namespace Ag1.Desktop.Views.Settings;

/// <summary>
/// Folders and tools → What each tier can reach: the four tiers in one thin frame, each its name and what it reads, writes and reaches as
/// key-value lines. Fixed text of what Windows and the Host enforce, so it needs no Host and shows no control.
/// </summary>
internal sealed class TiersView : UserControl, ISettingsTopicView
{
    public TiersView()
    {
        var page = new StackPanel();
        page.Children.Add(SettingsParts.Lead("What Windows and AG1 Sharp enforce for a process working for the agent, whatever the agent asks."));
        page.Children.Add(SettingsParts.Heading("What each tier can reach", first: true));
        page.Children.Add(SettingsParts.Frame(TierLine.All.Select(static tier => (UIElement)Row(tier))));
        Content = page;
    }

    public FrameworkElement View => this;

    public UIElement? TitleActions => null;

    public bool NeedsHost => false;

    public void Attach(ShellContext context)
    {
    }

    public Task ShowAsync(string page) => Task.CompletedTask;

    public void Left()
    {
    }

    private static StackPanel Row(TierLine tier)
    {
        var row = new StackPanel { Padding = new Thickness(16, 12, 16, 12), Spacing = 4 };
        row.Children.Add(new TextBlock { Text = tier.Tier, Style = SettingsParts.Style("Ag1SettingsName") });
        foreach ((string key, string value) in new[] { ("Reads", tier.Reads), ("Writes", tier.Writes), ("Reaches", tier.Reaches) })
        {
            var line = new Grid { ColumnSpacing = 16 };
            line.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(80) });
            line.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            line.Children.Add(new TextBlock { Text = key, Style = SettingsParts.Style("Ag1TextInterface"), Foreground = SettingsParts.Brush("Ag1SubtleForegroundBrush") });
            var words = new TextBlock { Text = char.ToUpperInvariant(value[0]) + value[1..], Style = SettingsParts.Style("Ag1TextInterface"), TextWrapping = TextWrapping.Wrap };
            Grid.SetColumn(words, 1);
            line.Children.Add(words);
            row.Children.Add(line);
        }

        AutomationProperties.SetName(row, tier.AccessibleName);
        return row;
    }
}
