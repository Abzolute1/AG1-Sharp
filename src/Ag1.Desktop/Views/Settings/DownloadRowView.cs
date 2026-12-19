using System.ComponentModel;
using Ag1.Desktop.Presentation.Pages;
using Microsoft.UI.Text;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Documents;
using Microsoft.UI.Xaml.Shapes;

namespace Ag1.Desktop.Views.Settings;

/// <summary>
/// One download's row (LocalModels-v11): its title with the quantisation quiet after it, where it comes from, Pause or Resume and
/// Cancel at the right; a 6 px bar on the control fill, filled light to the share fetched; under it the bytes of the total and the
/// percent at the left, the speed and the time left at the right, in tabular figures; a failure in plain words. It follows its row's
/// every change, four times a second while it runs, without moving anything but the bar and the figures.
/// </summary>
internal sealed class DownloadRowView : UserControl
{
    private readonly DownloadRow _row;
    private readonly bool _canChange;
    private readonly TextBlock _title = new() { Style = SettingsParts.Style("Ag1SettingsName") };
    private readonly TextBlock _line = new() { Style = SettingsParts.Style("Ag1SettingsLine") };
    private readonly Button _pause = new() { Style = SettingsParts.Style("Ag1SettingsButton") };
    private readonly Button _cancel = new() { Style = SettingsParts.Style("Ag1SettingsQuiet"), Content = "Cancel", Margin = new Thickness(0, 0, -SettingsParts.QuietInset, 0) };
    private readonly Grid _track = new() { Height = 6, Background = SettingsParts.Brush("Ag1ControlBrush"), CornerRadius = new CornerRadius(0) };
    private readonly Rectangle _fill = new() { Height = 6, RadiusX = 3, RadiusY = 3, Fill = SettingsParts.Brush("Ag1PrimaryBrush"), HorizontalAlignment = HorizontalAlignment.Left };
    private readonly TextBlock _done = Figure(primary: true);
    private readonly TextBlock _percent = Figure(primary: false);
    private readonly TextBlock _speed = Figure(primary: true);
    private readonly TextBlock _left = Figure(primary: false);
    private readonly TextBlock _failure = new() { Style = SettingsParts.Style("Ag1TextInterface"), TextWrapping = TextWrapping.Wrap };

    public DownloadRowView(DownloadRow row, bool canChange, Func<DownloadRow, Task> pause, Func<DownloadRow, Task> cancel)
    {
        ArgumentNullException.ThrowIfNull(row);
        _row = row;
        _canChange = canChange;
        var top = new Grid { ColumnSpacing = 12 };
        top.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        top.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        top.Children.Add(new StackPanel { Children = { _title, _line }, VerticalAlignment = VerticalAlignment.Center });
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, VerticalAlignment = VerticalAlignment.Center };
        buttons.Children.Add(_pause);
        buttons.Children.Add(_cancel);
        Grid.SetColumn(buttons, 1);
        top.Children.Add(buttons);

        // The 6 px track, its ends rounded by 3 px, clips the fill to its shape.
        var trackShape = new Border { CornerRadius = new CornerRadius(3), Child = _track, Height = 6 };
        _track.Children.Add(_fill);
        var figures = new Grid { ColumnSpacing = 16 };
        figures.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        figures.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        figures.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        figures.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        figures.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        Place(figures, _done, 0);
        Place(figures, _percent, 1);
        Place(figures, _speed, 3);
        Place(figures, _left, 4);

        var body = new StackPanel { Spacing = 12, Padding = new Thickness(44, 16, 16, 16) };
        body.Children.Add(top);
        body.Children.Add(trackShape);
        body.Children.Add(figures);
        body.Children.Add(_failure);
        Content = body;

        AutomationProperties.SetAutomationId(this, row.AutomationId);
        AutomationProperties.SetAutomationId(_pause, row.AutomationId + ".pause");
        AutomationProperties.SetAutomationId(_cancel, row.AutomationId + ".cancel");
        AutomationProperties.SetName(_cancel, "Cancel the download of " + row.Title + " and delete what was fetched");
        AutomationProperties.SetLiveSetting(_failure, Microsoft.UI.Xaml.Automation.Peers.AutomationLiveSetting.Polite);
        _pause.Click += (_, _) => Faults.Run(() => pause(_row));
        _cancel.Click += (_, _) => Faults.Run(() => cancel(_row));
        _track.SizeChanged += (_, _) => Show();
        Loaded += (_, _) =>
        {
            row.PropertyChanged += OnRowChanged;
            Show();
        };
        Unloaded += (_, _) => row.PropertyChanged -= OnRowChanged;
        Show();
    }

    private static TextBlock Figure(bool primary)
    {
        var figure = new TextBlock { Style = SettingsParts.Style("Ag1TextInterface"), TextWrapping = TextWrapping.NoWrap };
        Typography.SetNumeralAlignment(figure, FontNumeralAlignment.Tabular);
        if (!primary)
        {
            figure.Foreground = SettingsParts.Brush("Ag1SubtleForegroundBrush");
        }

        return figure;
    }

    private static void Place(Grid grid, FrameworkElement element, int column)
    {
        Grid.SetColumn(element, column);
        grid.Children.Add(element);
    }

    private void OnRowChanged(object? sender, PropertyChangedEventArgs args)
    {
        if (args.PropertyName is nameof(DownloadRow.Body) or nameof(DownloadRow.IsBusy))
        {
            Show();
        }
    }

    private void Show()
    {
        DownloadRow row = _row;
        string[] parts = row.Title.Split(' ');
        string quantisation = parts.Length > 1 && parts[^1].Contains('_', StringComparison.Ordinal) ? parts[^1] : string.Empty;
        _title.Inlines.Clear();
        _title.Inlines.Add(new Run { Text = quantisation.Length > 0 ? row.Title[..^quantisation.Length].TrimEnd() : row.Title });
        if (quantisation.Length > 0)
        {
            _title.Inlines.Add(new Run { Text = " " + quantisation, FontFamily = (Microsoft.UI.Xaml.Media.FontFamily)Application.Current.Resources["Ag1InterfaceFont"], FontWeight = FontWeights.Normal, Foreground = SettingsParts.Brush("Ag1SubtleForegroundBrush") });
        }

        _line.Text = row.Line;
        _pause.Content = row.CanResume ? "Resume" : "Pause";
        _pause.Visibility = row.CanPause || row.CanResume ? Visibility.Visible : Visibility.Collapsed;
        _pause.IsEnabled = _canChange && !row.IsBusy;
        _cancel.IsEnabled = _canChange && !row.IsBusy;
        AutomationProperties.SetName(_pause, (row.CanResume ? "Resume" : "Pause") + " the download of " + row.Title);
        _fill.Width = Math.Max(row.Fraction * _track.ActualWidth, row.Fraction > 0 ? 6 : 0);
        _fill.Visibility = row.KnowsTotal ? Visibility.Visible : Visibility.Collapsed;
        _done.Text = row.Done;
        _percent.Text = row.Percent;
        _speed.Text = row.Speed;
        _left.Text = row.Left;
        _failure.Text = row.Failure;
        _failure.Visibility = row.IsFailed ? Visibility.Visible : Visibility.Collapsed;
        AutomationProperties.SetName(this, row.AccessibleName);
    }
}
