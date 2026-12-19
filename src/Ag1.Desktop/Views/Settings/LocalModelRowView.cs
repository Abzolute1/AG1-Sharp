using System.Collections.Specialized;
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
/// One model of the library (LocalModels-v11): a 60 px row that opens in place, a chevron, the name with its quantisation quiet after
/// it, its fit in words (a problem plainly, with the outline mark), its size at the right in tabular figures; opened, the row and its settings sit on the raised fill, the main
/// settings in two columns (<see cref="LocalSettingView"/>), the backend among them, then "All settings", "Reset to suggested" and
/// "Forget this model". A field saves when it is left or Enter is pressed; a choice at once.
/// </summary>
internal sealed class LocalModelRowView : UserControl
{
    private readonly LocalModelRow _row;
    private TextBlock? _commandLine;
    private bool _fillQueued;
    private readonly LocalModelsViewModel _models;
    private readonly Button _header = new() { Style = SettingsParts.Style("Ag1SettingsRow") };
    private readonly Polyline _chevron = new() { Width = 16, Height = 16, Stroke = SettingsParts.Brush("Ag1SubtleForegroundBrush"), StrokeThickness = 1.2, VerticalAlignment = VerticalAlignment.Center };
    private readonly TextBlock _name = new() { Style = SettingsParts.Style("Ag1SettingsName") };
    private readonly StateLine _fit = new(new TextBlock { Style = SettingsParts.Style("Ag1SettingsLine") });
    private readonly TextBlock _size = new() { Style = SettingsParts.Style("Ag1SettingsLine"), VerticalAlignment = VerticalAlignment.Center };
    private readonly StackPanel _panel = new() { Spacing = 16, Padding = new Thickness(44, 4, 16, 16) };
    private readonly Grid _main = new() { ColumnSpacing = 24, RowSpacing = 16 };
    private readonly StackPanel _more = new() { Spacing = 16 };
    private readonly Button _all = new() { Style = SettingsParts.Style("Ag1SettingsButton") };
    private readonly Button _reset = new() { Style = SettingsParts.Style("Ag1SettingsQuiet"), Content = "Reset to suggested" };
    private readonly Button _forget = new() { Style = SettingsParts.Style("Ag1SettingsQuiet"), Content = "Forget this model" };
    private readonly Button _keep = new() { Style = SettingsParts.Style("Ag1SettingsQuiet"), Content = "Keep it" };
    private readonly TextBlock _forgetWords = new() { Style = SettingsParts.Style("Ag1SettingsHelp"), TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0) };
    private readonly RadioButton _start = new() { GroupName = "localmodels.start", Content = "Start the local server with this model", MinWidth = 0, Margin = new Thickness(0) };
    private bool _showing;

    public LocalModelRowView(LocalModelRow row, LocalModelsViewModel models)
    {
        ArgumentNullException.ThrowIfNull(row);
        ArgumentNullException.ThrowIfNull(models);
        (_row, _models) = (row, models);
        var head = new Grid { ColumnSpacing = 12 };
        head.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(16) });
        head.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        head.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        head.Children.Add(_chevron);
        var words = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
        words.Children.Add(_name);
        words.Children.Add(_fit);
        Grid.SetColumn(words, 1);
        head.Children.Add(words);
        Typography.SetNumeralAlignment(_size, FontNumeralAlignment.Tabular);
        Grid.SetColumn(_size, 2);
        head.Children.Add(_size);
        _header.Content = head;
        _header.Click += (_, _) => Faults.Run(ToggleAsync);
        AutomationProperties.SetAutomationId(_header, row.AutomationId);

        _main.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        _main.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        _panel.Children.Add(StartChoice());
        _panel.Children.Add(_main);
        _panel.Children.Add(_more);
        var actions = new Grid { ColumnSpacing = 8 };
        actions.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        actions.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        actions.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        actions.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        actions.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        Place(actions, _all, 0);
        Place(actions, _reset, 1);
        Place(actions, _keep, 3);
        Place(actions, _forget, 4);
        _panel.Children.Add(actions);
        _panel.Children.Add(_forgetWords);
        _all.Click += (_, _) => _row.ShowsAll = !_row.ShowsAll;
        _reset.Click += (_, _) => Faults.Run(() => _models.ResetAsync(_row, CancellationToken.None));
        _forget.Click += (_, _) => Faults.Run(() => _models.ForgetAsync(_row, CancellationToken.None));
        _keep.Click += (_, _) => _row.IsForgetting = false;
        AutomationProperties.SetAutomationId(_all, row.AutomationId + ".all");
        AutomationProperties.SetAutomationId(_reset, row.AutomationId + ".reset");
        AutomationProperties.SetAutomationId(_forget, row.AutomationId + ".forget");
        AutomationProperties.SetName(_reset, "Reset every setting of " + row.Name + " to the suggestion for this PC");

        var whole = new StackPanel();
        whole.Children.Add(_header);
        whole.Children.Add(_panel);
        Content = whole;
        Loaded += OnLoaded;
        Unloaded += OnUnloaded;
    }

    private async Task ToggleAsync()
    {
        _ = _header.Focus(FocusState.Programmatic);
        await _models.ToggleAsync(_row, CancellationToken.None).ConfigureAwait(true);
        if (_row.IsOpen && IsLoaded && _header.FocusState != FocusState.Unfocused)
        {
            _header.StartBringIntoView(new BringIntoViewOptions { VerticalAlignmentRatio = 0.18, AnimationDesired = false });
        }
    }

    private void OnLoaded(object sender, RoutedEventArgs args)
    {
        _row.PropertyChanged += OnRowChanged;
        _row.Main.CollectionChanged += OnSettingsChanged;
        _row.More.CollectionChanged += OnSettingsChanged;
        _row.Advanced.CollectionChanged += OnSettingsChanged;
        Show();
        Fill();
    }

    private void OnUnloaded(object sender, RoutedEventArgs args)
    {
        _row.PropertyChanged -= OnRowChanged;
        _row.Main.CollectionChanged -= OnSettingsChanged;
        _row.More.CollectionChanged -= OnSettingsChanged;
        _row.Advanced.CollectionChanged -= OnSettingsChanged;
    }

    /// <summary>
    /// "Start the local server with this model" (D-P8-97): one choice across the rows, as one group of radio buttons, with what it does
    /// under it; saved in the Host at once, and what shows after is the Host's answer.
    /// </summary>
    private StackPanel StartChoice()
    {
        var choice = new StackPanel();
        choice.Children.Add(_start);
        choice.Children.Add(new TextBlock { Text = LocalModelsViewModel.StartHelp, Style = SettingsParts.Style("Ag1SettingsHelp"), TextWrapping = TextWrapping.Wrap, Margin = new Thickness(28, 0, 0, 0) });
        AutomationProperties.SetAutomationId(_start, _row.AutomationId + ".start");
        AutomationProperties.SetName(_start, "Start the local server with " + _row.Name);
        _start.Checked += (_, _) =>
        {
            if (!_showing)
            {
                Faults.Run(async () =>
                {
                    _ = await _models.ChooseStartAsync(_row, CancellationToken.None).ConfigureAwait(true);
                    Show();
                });
            }
        };
        return choice;
    }

    private static void Place(Grid grid, FrameworkElement element, int column)
    {
        Grid.SetColumn(element, column);
        grid.Children.Add(element);
    }

    private void OnRowChanged(object? sender, PropertyChangedEventArgs args) => DispatcherQueue.TryEnqueue(() =>
    {
        Show();
        if (args.PropertyName is nameof(LocalModelRow.ShowsAll) or nameof(LocalModelRow.BackendId))
        {
            ScheduleFill();
        }
        else if (args.PropertyName is nameof(LocalModelRow.CommandLine) && _row.ShowsAll)
        {
            if (_commandLine is not null && _row.CommandLine.Length != 0)
            {
                _commandLine.Text = "llama-server " + _row.CommandLine;
            }
            else
            {
                ScheduleFill();
            }
        }
    });

    private void OnSettingsChanged(object? sender, NotifyCollectionChangedEventArgs args) => ScheduleFill();

    private void ScheduleFill()
    {
        if (!_fillQueued)
        {
            _fillQueued = DispatcherQueue.TryEnqueue(() =>
            {
                _fillQueued = false;
                if (IsLoaded)
                {
                    Fill();
                }
            });
        }
    }

    private void Show()
    {
        LocalModelRow row = _row;
        _name.Inlines.Clear();
        _name.Inlines.Add(new Run { Text = row.Name });
        if (row.Quantisation.Length > 0)
        {
            _name.Inlines.Add(new Run { Text = " " + row.Quantisation, FontFamily = (Microsoft.UI.Xaml.Media.FontFamily)Application.Current.Resources["Ag1InterfaceFont"], FontWeight = FontWeights.Normal, Foreground = SettingsParts.Brush("Ag1SubtleForegroundBrush") });
        }

        SettingsParts.Dotted(_fit.Words, [row.FitWords, row.StartWords]);
        _fit.Show(row.Tone);
        _showing = true;
        _start.IsChecked = row.Starts;
        _start.IsEnabled = _models.CanChooseStart && !row.IsBusy;
        _showing = false;
        _size.Text = row.Size;
        _chevron.Points = row.IsOpen ? [new(4, 6), new(8, 10), new(12, 6)] : [new(6, 4), new(10, 8), new(6, 12)];
        _header.Background = SettingsParts.Brush(row.IsOpen ? "Ag1ControlDisabledBrush" : "Ag1TransparentBrush");
        _panel.Background = SettingsParts.Brush("Ag1ControlDisabledBrush");
        _panel.Visibility = row.IsOpen ? Visibility.Visible : Visibility.Collapsed;
        _all.Content = row.ShowsAll ? "Fewer settings" : "All settings";
        _all.IsEnabled = _reset.IsEnabled = _forget.IsEnabled = _models.CanChange && !row.IsBusy;
        _forget.Content = row.IsForgetting ? "Forget it" : "Forget this model";
        _keep.Visibility = row.IsForgetting ? Visibility.Visible : Visibility.Collapsed;
        _forgetWords.Text = row.IsForgetting ? row.Name + " leaves your models. Its file stays where it is, and its settings are kept should you add it again." : string.Empty;
        _forgetWords.Visibility = row.IsForgetting ? Visibility.Visible : Visibility.Collapsed;
        AutomationProperties.SetName(_header, row.AccessibleName);
        AutomationProperties.SetName(_forget, row.IsForgetting ? "Forget " + row.Name + " now; its file is not touched" : "Forget " + row.Name + "; asks first");
    }

    /// <summary>The settings: the main three and the backend in two columns, then every other when "All settings" is on.</summary>
    private void Fill()
    {
        _main.Children.Clear();
        _main.RowDefinitions.Clear();
        var cells = new List<FrameworkElement>();
        cells.AddRange(_row.Main.Take(2).Select(Setting));
        cells.Add(Backend());
        cells.AddRange(_row.Main.Skip(2).Select(Setting));
        for (int index = 0; index < cells.Count; index++)
        {
            if (index % 2 == 0)
            {
                _main.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            }

            Grid.SetRow(cells[index], index / 2);
            Grid.SetColumn(cells[index], index % 2);
            _main.Children.Add(cells[index]);
        }

        _commandLine = null;
        _more.Children.Clear();
        _more.Visibility = _row.ShowsAll ? Visibility.Visible : Visibility.Collapsed;
        if (!_row.ShowsAll)
        {
            return;
        }

        _more.Children.Add(Columns(_row.More.Select(Setting)));
        if (_row.Advanced.Count > 0)
        {
            _more.Children.Add(new TextBlock { Text = "Advanced", Style = SettingsParts.Style("Ag1TextGroupLabel"), Margin = new Thickness(0, 8, 0, 0) });
            _more.Children.Add(Columns(_row.Advanced.Select(Setting)));
        }

        if (_row.CommandLine.Length > 0)
        {
            var command = new StackPanel();
            command.Children.Add(new TextBlock { Text = "What llama-server is given", Style = SettingsParts.Style("Ag1SettingsSmallLabel") });
            var line = new TextBlock { Text = "llama-server " + _row.CommandLine, Style = SettingsParts.Style("Ag1TextCode"), Foreground = SettingsParts.Brush("Ag1MutedForegroundBrush"), TextWrapping = TextWrapping.Wrap };
            _commandLine = line;
            AutomationProperties.SetAutomationId(line, _row.AutomationId + ".command");
            command.Children.Add(line);
            command.Children.Add(new TextBlock { Text = "AG1 Sharp adds the model, its address and its port itself.", Style = SettingsParts.Style("Ag1SettingsHelp") });
            _more.Children.Add(command);
        }
    }

    private static Grid Columns(IEnumerable<FrameworkElement> cells)
    {
        var grid = new Grid { ColumnSpacing = 24, RowSpacing = 16 };
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        int index = 0;
        foreach (FrameworkElement cell in cells)
        {
            if (index % 2 == 0)
            {
                grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            }

            Grid.SetRow(cell, index / 2);
            Grid.SetColumn(cell, index % 2);
            grid.Children.Add(cell);
            index++;
        }

        return grid;
    }

    private FrameworkElement Setting(LocalSettingRow setting) => new LocalSettingView(setting, _models.CanChange, (key, value) => _models.WriteAsync(_row, key, value, CancellationToken.None), () => _models.WriteAsync(_row, setting, CancellationToken.None));

    /// <summary>The backend this model runs on: the default, or one pinned to it; kept per model.</summary>
    private StackPanel Backend()
    {
        var cell = new StackPanel { MinWidth = 0 };
        cell.Children.Add(new TextBlock { Text = "Backend", Style = SettingsParts.Style("Ag1SettingsSmallLabel") });
        var choice = new ComboBox { Style = SettingsParts.Style("Ag1SettingsComboBox"), ItemsSource = _models.Backends, IsEnabled = _models.CanChange };
        int at = _models.BackendIds.ToList().IndexOf(_row.BackendId);
        choice.SelectedIndex = at < 0 ? 0 : at;
        choice.SelectionChanged += (_, _) => Faults.Run(() => _models.PinAsync(_row, choice.SelectedIndex, CancellationToken.None));
        AutomationProperties.SetAutomationId(choice, "localmodels.setting.backend");
        AutomationProperties.SetName(choice, "Backend: the program that runs " + _row.Name);
        cell.Children.Add(choice);
        cell.Children.Add(new TextBlock { Text = "The program that runs the model. Kept per model; a new download never changes it.", Style = SettingsParts.Style("Ag1SettingsHelp"), TextWrapping = TextWrapping.Wrap });
        if (_models.SettingsNote(_row) is { Length: > 0 } note)
        {
            var notPassed = new TextBlock { Text = note, Style = SettingsParts.Style("Ag1SettingsHelp"), TextWrapping = TextWrapping.Wrap };
            AutomationProperties.SetAutomationId(notPassed, _row.AutomationId + ".notpassed");
            cell.Children.Add(notPassed);
        }

        return cell;
    }
}
