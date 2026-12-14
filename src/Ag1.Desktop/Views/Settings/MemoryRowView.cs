using System.ComponentModel;
using Ag1.Desktop.Presentation.Pages;
using Microsoft.UI.Text;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Documents;

namespace Ag1.Desktop.Views.Settings;

/// <summary>
/// One model on Models → Working memory: its name with where it runs quiet after it, the one line on its choice's trade under it, and at
/// the right the segmented choice of Auto, Lean, Balanced and Roomy, saved at once. "Advanced" opens, in place, one field for an exact
/// ceiling in tokens, saved as it is left or Enter is pressed. What is checked is always what the Host holds.
/// </summary>
internal sealed class MemoryRowView : UserControl
{
    /// <summary>The least room for the model's words beside the choice before the choice goes under them.</summary>
    private const double ReadableWords = 200;

    private readonly MemoryRow _row;
    private readonly MemoryViewModel _page;
    private readonly StackPanel _choices = new() { Orientation = Orientation.Horizontal };
    private readonly TextBlock _trade = new() { Style = SettingsParts.Style("Ag1SettingsLine"), TextWrapping = TextWrapping.Wrap };
    private readonly Button _advanced = new() { Style = SettingsParts.Style("Ag1SettingsQuiet"), Content = "Advanced", Margin = new Thickness(0, 4, -SettingsParts.QuietInset, 0), HorizontalAlignment = HorizontalAlignment.Right };
    private readonly StackPanel _ceiling = new() { Margin = new Thickness(0, 8, 0, 4) };
    private readonly TextBox _field = new() { Style = SettingsParts.Style("Ag1SettingsTextBox"), Width = 160, HorizontalAlignment = HorizontalAlignment.Left, PlaceholderText = "Not set" };
    private bool _showing;

    public MemoryRowView(MemoryRow row, MemoryViewModel page)
    {
        ArgumentNullException.ThrowIfNull(row);
        ArgumentNullException.ThrowIfNull(page);
        (_row, _page) = (row, page);

        var name = new TextBlock { Style = SettingsParts.Style("Ag1SettingsName"), TextWrapping = TextWrapping.Wrap };
        name.Inlines.Add(new Run { Text = row.Name });
        name.Inlines.Add(new Run { Text = "  " + row.Line, FontFamily = (Microsoft.UI.Xaml.Media.FontFamily)Application.Current.Resources["Ag1InterfaceFont"], FontWeight = FontWeights.Normal, Foreground = SettingsParts.Brush("Ag1SubtleForegroundBrush") });
        var words = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
        words.Children.Add(name);
        words.Children.Add(_trade);

        foreach ((string key, string label) in MemoryWords.Choices)
        {
            var choice = new RadioButton { Content = label, Style = SettingsParts.Style("Ag1ChoiceRadio"), Tag = key, GroupName = row.AutomationId };
            AutomationProperties.SetAutomationId(choice, row.AutomationId + "." + key);
            AutomationProperties.SetName(choice, label + ": " + MemoryWords.Trade(key, null));
            choice.Checked += (_, _) => Faults.Run(() => ChooseAsync(key));
            choice.KeyDown += OnChoiceKey;
            _choices.Children.Add(choice);
        }

        AutomationProperties.SetAutomationId(_choices, row.AutomationId);
        AutomationProperties.SetName(_choices, "Working memory of " + row.Name);
        SettingsParts.Even(_choices);
        var segment = new Border { Style = SettingsParts.Style("Ag1SegmentFrame"), Child = _choices, HorizontalAlignment = HorizontalAlignment.Right };
        var side = new StackPanel { VerticalAlignment = VerticalAlignment.Top };
        side.Children.Add(segment);
        side.Children.Add(_advanced);

        var head = new Grid { ColumnSpacing = 24 };
        head.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        head.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        words.VerticalAlignment = VerticalAlignment.Top;
        head.Children.Add(words);
        Grid.SetColumn(side, 1);
        head.Children.Add(side);
        Fold(head, side, segment);

        _ceiling.Children.Add(new TextBlock { Text = "Exact ceiling in tokens", Style = SettingsParts.Style("Ag1SettingsSmallLabel") });
        Typography.SetNumeralAlignment(_field, FontNumeralAlignment.Tabular);
        AutomationProperties.SetAutomationId(_field, row.AutomationId + ".ceiling");
        AutomationProperties.SetName(_field, "Exact ceiling in tokens for " + row.Name);
        _field.TextChanged += (_, _) => row.CeilingText = _field.Text;
        _field.LostFocus += (_, _) => Faults.Run(() => _page.WriteCeilingAsync(_row, CancellationToken.None));
        _field.KeyDown += (_, args) =>
        {
            if (args.Key == Windows.System.VirtualKey.Enter)
            {
                args.Handled = true;
                Faults.Run(() => _page.WriteCeilingAsync(_row, CancellationToken.None));
            }
        };
        _ceiling.Children.Add(_field);
        _ceiling.Children.Add(new TextBlock
        {
            Text = "The most the model keeps in view, from 4,096 to 10,000,000 tokens. It replaces the choice above; empty the field to go back to Auto.",
            Style = SettingsParts.Style("Ag1SettingsHelp"),
            TextWrapping = TextWrapping.Wrap,
        });
        AutomationProperties.SetAutomationId(_advanced, row.AutomationId + ".advanced");
        _advanced.Click += (_, _) => _row.IsAdvancedOpen = !_row.IsAdvancedOpen;

        var whole = new StackPanel { Padding = new Thickness(16, 12, 12, 12) };
        whole.Children.Add(head);
        whole.Children.Add(_ceiling);
        Content = whole;
        row.PropertyChanged += OnRowChanged;
        Show();
    }

    /// <summary>
    /// The four even segments hold about 350 px: in a narrow column (a small window or a large interface size) they would leave the
    /// model's words a few to a line, so below <see cref="ReadableWords"/> for the words the choice goes under them, at the left.
    /// </summary>
    private static void Fold(Grid head, FrameworkElement side, FrameworkElement segment)
    {
        head.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        head.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        head.SizeChanged += (_, args) =>
        {
            bool under = args.NewSize.Width - side.DesiredSize.Width - head.ColumnSpacing < ReadableWords;
            Grid.SetRow(side, under ? 1 : 0);
            Grid.SetColumn(side, under ? 0 : 1);
            Grid.SetColumnSpan(side, under ? 2 : 1);
            head.RowSpacing = under ? 12 : 0;
            segment.HorizontalAlignment = under ? HorizontalAlignment.Left : HorizontalAlignment.Right;
        };
    }

    private void OnRowChanged(object? sender, PropertyChangedEventArgs args)
    {
        if (args.PropertyName is nameof(MemoryRow.CeilingText))
        {
            // The field is the owner's while they type in it; the Host's answer shows once it is left.
            if (_field.FocusState == FocusState.Unfocused && !string.Equals(_field.Text, _row.CeilingText, StringComparison.Ordinal))
            {
                _ = DispatcherQueue.TryEnqueue(() => _field.Text = _row.CeilingText);
            }

            return;
        }

        _ = DispatcherQueue.TryEnqueue(Show);
    }

    private void Show()
    {
        _showing = true;
        bool enabled = _page.CanChange && !_row.IsBusy;
        for (int index = 0; index < _choices.Children.Count; index++)
        {
            var choice = (RadioButton)_choices.Children[index];
            choice.IsChecked = index == _row.ChoiceIndex;
            choice.IsEnabled = enabled;
        }

        _showing = false;
        _field.IsEnabled = enabled;
        _trade.Text = _row.Trade;
        _ceiling.Visibility = _row.IsAdvancedOpen ? Visibility.Visible : Visibility.Collapsed;
        _advanced.Content = _row.IsAdvancedOpen ? "Hide advanced" : "Advanced";
        AutomationProperties.SetName(_advanced, (_row.IsAdvancedOpen ? "Hide the exact ceiling of " : "Set an exact ceiling in tokens for ") + _row.Name);
        if (_field.FocusState == FocusState.Unfocused)
        {
            _field.Text = _row.CeilingText;
        }
    }

    private async Task ChooseAsync(string key)
    {
        if (_showing)
        {
            return;
        }

        _ = await _page.ChooseAsync(_row, key, CancellationToken.None).ConfigureAwait(true);
        Show();
    }

    /// <summary>The arrow keys move along the segments, as in any segmented choice.</summary>
    private void OnChoiceKey(object sender, Microsoft.UI.Xaml.Input.KeyRoutedEventArgs args)
    {
        int step = args.Key switch
        {
            Windows.System.VirtualKey.Left or Windows.System.VirtualKey.Up => -1,
            Windows.System.VirtualKey.Right or Windows.System.VirtualKey.Down => 1,
            _ => 0,
        };
        int at = _choices.Children.IndexOf((UIElement)sender) + step;
        if (step == 0 || at < 0 || at >= _choices.Children.Count)
        {
            return;
        }

        args.Handled = true;
        var next = (RadioButton)_choices.Children[at];
        _ = next.Focus(FocusState.Keyboard);
        next.IsChecked = true;
    }
}
