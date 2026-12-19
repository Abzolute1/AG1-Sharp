using System.ComponentModel;
using Ag1.Desktop.Presentation.Pages;
using Microsoft.UI.Text;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Documents;

namespace Ag1.Desktop.Views.Settings;

/// <summary>
/// A model that can be downloaded: its name with the quantisation quiet after it, its fit on this PC in words (known before anything is
/// fetched), what it is good for, its publisher and licence; its size and Download at the right, or "In your models".
/// </summary>
internal sealed class CatalogRowView : UserControl
{
    private readonly CatalogRow _row;
    private readonly Button _download = new() { Style = SettingsParts.Style("Ag1SettingsButton"), Content = "Download" };
    private readonly TextBlock _state = new() { Style = SettingsParts.Style("Ag1SettingsLine"), VerticalAlignment = VerticalAlignment.Center };

    public CatalogRowView(CatalogRow row, bool canChange, Func<CatalogRow, Task> download)
    {
        ArgumentNullException.ThrowIfNull(row);
        _row = row;
        var grid = new Grid { MinHeight = 76, Padding = new Thickness(16, 12, 16, 12), ColumnSpacing = 16 };
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        var name = new TextBlock { Style = SettingsParts.Style("Ag1SettingsName") };
        name.Inlines.Add(new Run { Text = row.Title });
        if (row.Quantisation.Length > 0)
        {
            name.Inlines.Add(new Run { Text = " " + row.Quantisation, FontFamily = (Microsoft.UI.Xaml.Media.FontFamily)Application.Current.Resources["Ag1InterfaceFont"], FontWeight = FontWeights.Normal, Foreground = SettingsParts.Brush("Ag1SubtleForegroundBrush") });
        }

        var fit = new StateLine(new TextBlock { Style = SettingsParts.Style("Ag1SettingsLine") });
        fit.Show(row.FitWords, row.Tone);
        var words = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
        words.Children.Add(name);
        words.Children.Add(fit);
        words.Children.Add(new TextBlock { Text = row.Line, Style = SettingsParts.Style("Ag1TextHelp"), TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 4, 0, 0) });
        grid.Children.Add(words);
        var size = new TextBlock { Text = row.Size, Style = SettingsParts.Style("Ag1SettingsLine"), VerticalAlignment = VerticalAlignment.Center };
        Typography.SetNumeralAlignment(size, FontNumeralAlignment.Tabular);
        Grid.SetColumn(size, 1);
        grid.Children.Add(size);
        var end = new Grid { VerticalAlignment = VerticalAlignment.Center, MinWidth = 96 };
        end.Children.Add(_download);
        end.Children.Add(_state);
        Grid.SetColumn(end, 2);
        grid.Children.Add(end);
        Content = grid;
        _download.IsEnabled = canChange;
        _download.HorizontalAlignment = HorizontalAlignment.Right;
        _state.HorizontalAlignment = HorizontalAlignment.Right;
        _download.Click += (_, _) => Faults.Run(() => download(_row));
        AutomationProperties.SetAutomationId(this, row.AutomationId);
        AutomationProperties.SetName(this, row.AccessibleName);
        AutomationProperties.SetAutomationId(_download, row.AutomationId + ".download");
        AutomationProperties.SetName(_download, "Download " + row.Title + " " + row.Quantisation + ", " + row.Size);
        Loaded += (_, _) =>
        {
            row.PropertyChanged += OnRowChanged;
            Show();
        };
        Unloaded += (_, _) => row.PropertyChanged -= OnRowChanged;
        Show();
    }

    private void OnRowChanged(object? sender, PropertyChangedEventArgs args) => DispatcherQueue.TryEnqueue(Show);

    private void Show()
    {
        AutomationProperties.SetName(this, _row.AccessibleName);
        _download.Visibility = _row.CanDownload ? Visibility.Visible : Visibility.Collapsed;
        _state.Text = _row.InLibrary ? "In your models" : _row.IsStarted ? "Downloading" : string.Empty;
        _state.Visibility = _row.CanDownload ? Visibility.Collapsed : Visibility.Visible;
    }
}
