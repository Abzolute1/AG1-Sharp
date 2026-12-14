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
/// One backend (Models → Backends), as a row of the frame that opens in place: a chevron, the name with "Default" quiet after it, its
/// build at the right in tabular figures, its description, and a quiet line of where it comes from and the models pinned to it (a
/// missing <c>llama-server.exe</c> said plainly, with the outline mark). Opened on the raised fill: the name and the description as fields that save
/// when left or on Enter, the folder (for one started by its own command, that command), Set as default, and Remove, which says first
/// what it will do.
/// </summary>
internal sealed class BackendRowView : UserControl
{
    private readonly BackendRow _row;
    private readonly BackendsViewModel _page;
    private readonly Button _header = new() { Style = SettingsParts.Style("Ag1SettingsRow"), Height = double.NaN, MinHeight = 60, Padding = new Thickness(16, 12, 16, 12) };
    private readonly Polyline _chevron = new() { Width = 16, Height = 16, Stroke = SettingsParts.Brush("Ag1SubtleForegroundBrush"), StrokeThickness = 1.2, VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(0, 2, 0, 0) };
    private readonly TextBlock _name = new() { Style = SettingsParts.Style("Ag1SettingsName"), TextTrimming = TextTrimming.CharacterEllipsis };
    private readonly TextBlock _description = new() { Style = SettingsParts.Style("Ag1SettingsLine"), TextWrapping = TextWrapping.Wrap };
    private readonly StateLine _line = new(new TextBlock { Style = SettingsParts.Style("Ag1SettingsLine"), TextWrapping = TextWrapping.Wrap });
    private readonly TextBlock _build = new() { Style = SettingsParts.Style("Ag1SettingsLine"), VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(0, 1, 0, 0) };
    private readonly StackPanel _panel = new() { Spacing = 16, Padding = new Thickness(44, 4, 16, 16) };
    private readonly TextBox _nameField = new() { Style = SettingsParts.Style("Ag1SettingsTextBox"), MinWidth = 0, HorizontalAlignment = HorizontalAlignment.Stretch };
    private readonly TextBox _descriptionField = new() { Style = SettingsParts.Style("Ag1SettingsTextBox"), MinWidth = 0, HorizontalAlignment = HorizontalAlignment.Stretch, PlaceholderText = "A few words, such as what it was built for" };
    private readonly StackPanel _facts = new();
    private readonly Button _default = new() { Style = SettingsParts.Style("Ag1SettingsButton"), Content = "Set as default" };
    private readonly TextBlock _isDefault = new() { Style = SettingsParts.Style("Ag1SettingsHelp"), Text = "Models that are not pinned to another backend run on this one.", VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0) };
    private readonly Button _keep = new() { Style = SettingsParts.Style("Ag1SettingsQuiet"), Content = "Keep it" };
    private readonly Button _remove = new() { Style = SettingsParts.Style("Ag1SettingsQuiet") };
    private readonly TextBlock _removeWords = new() { Style = SettingsParts.Style("Ag1SettingsHelp"), TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0) };

    public BackendRowView(BackendRow row, BackendsViewModel page)
    {
        ArgumentNullException.ThrowIfNull(row);
        ArgumentNullException.ThrowIfNull(page);
        (_row, _page) = (row, page);
        _header.Content = Head();
        _header.Click += (_, _) => _page.Toggle(_row);
        AutomationProperties.SetAutomationId(_header, row.AutomationId);

        _panel.Children.Add(Fields());
        _panel.Children.Add(_facts);
        _panel.Children.Add(Actions());
        _panel.Children.Add(_removeWords);
        _default.Click += (_, _) => Faults.Run(() => _page.SetDefaultAsync(_row, CancellationToken.None));
        _remove.Click += (_, _) => Faults.Run(() => _page.RemoveAsync(_row, CancellationToken.None));
        _keep.Click += (_, _) => _row.IsRemoving = false;
        AutomationProperties.SetAutomationId(_default, row.AutomationId + ".default");
        AutomationProperties.SetAutomationId(_remove, row.AutomationId + ".remove");
        AutomationProperties.SetAutomationId(_keep, row.AutomationId + ".keep");
        AutomationProperties.SetLiveSetting(_removeWords, Microsoft.UI.Xaml.Automation.Peers.AutomationLiveSetting.Polite);

        var whole = new StackPanel();
        whole.Children.Add(_header);
        whole.Children.Add(_panel);
        Content = whole;
        row.PropertyChanged += OnRowChanged;
        Unloaded += (_, _) => row.PropertyChanged -= OnRowChanged;
        Show();
    }

    private Grid Head()
    {
        var head = new Grid { ColumnSpacing = 12 };
        head.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(16) });
        head.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        head.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        head.Children.Add(_chevron);
        var words = new StackPanel();
        words.Children.Add(_name);
        words.Children.Add(_description);
        words.Children.Add(_line);
        Grid.SetColumn(words, 1);
        head.Children.Add(words);
        Typography.SetNumeralAlignment(_build, FontNumeralAlignment.Tabular);
        Grid.SetColumn(_build, 2);
        head.Children.Add(_build);
        return head;
    }

    /// <summary>The name and the description, side by side; each saves when it is left or Enter is pressed, Escape puts it back.</summary>
    private Grid Fields()
    {
        var fields = new Grid { ColumnSpacing = 24 };
        fields.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        fields.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(2, GridUnitType.Star) });
        fields.Children.Add(Field("Name", _nameField, ".name", "Shown in the backend menus.", () => _row.NameText = _nameField.Text, () => _page.RenameAsync(_row, CancellationToken.None), () => _row.Name));
        FrameworkElement description = Field("Description", _descriptionField, ".description", "Empty for none.", () => _row.DescriptionText = _descriptionField.Text, () => _page.DescribeAsync(_row, CancellationToken.None), () => _row.Description);
        Grid.SetColumn(description, 1);
        fields.Children.Add(description);
        return fields;
    }

    private StackPanel Field(string label, TextBox field, string suffix, string help, Action typed, Func<Task<bool>> save, Func<string> kept)
    {
        var cell = new StackPanel { MinWidth = 0 };
        cell.Children.Add(new TextBlock { Text = label, Style = SettingsParts.Style("Ag1SettingsSmallLabel") });
        AutomationProperties.SetAutomationId(field, _row.AutomationId + suffix);
        AutomationProperties.SetName(field, label + " of " + _row.Name);
        field.TextChanged += (_, _) => typed();
        field.LostFocus += (_, _) => Faults.Run(save);
        field.KeyDown += (_, args) =>
        {
            if (args.Key == Windows.System.VirtualKey.Enter)
            {
                args.Handled = true;
                Faults.Run(save);
            }
            else if (args.Key == Windows.System.VirtualKey.Escape)
            {
                args.Handled = true;
                field.Text = kept();
            }
        };
        cell.Children.Add(field);
        cell.Children.Add(new TextBlock { Text = help, Style = SettingsParts.Style("Ag1SettingsHelp"), TextWrapping = TextWrapping.Wrap });
        return cell;
    }

    private Grid Actions()
    {
        var actions = new Grid { ColumnSpacing = 8 };
        actions.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        actions.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        actions.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        actions.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        actions.Children.Add(_default);
        actions.Children.Add(_isDefault);
        Grid.SetColumn(_keep, 2);
        actions.Children.Add(_keep);
        Grid.SetColumn(_remove, 3);
        actions.Children.Add(_remove);
        return actions;
    }

    private void OnRowChanged(object? sender, PropertyChangedEventArgs args) => DispatcherQueue.TryEnqueue(Show);

    private void Show()
    {
        BackendRow row = _row;
        _name.Inlines.Clear();
        _name.Inlines.Add(new Run { Text = row.Name });
        if (row.IsDefault)
        {
            _name.Inlines.Add(new Run { Text = "  Default", FontFamily = (Microsoft.UI.Xaml.Media.FontFamily)Application.Current.Resources["Ag1InterfaceFont"], FontWeight = FontWeights.Normal, Foreground = SettingsParts.Brush("Ag1SubtleForegroundBrush") });
        }

        _description.Text = row.Description;
        _description.Visibility = row.Description.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
        SettingsParts.Dotted(_line.Words, [row.Missing, row.Source, row.Pinned]);
        _line.Show(row.IsMissing ? StateTone.Problem : StateTone.None);
        _build.Text = row.Version;
        _chevron.Points = row.IsOpen ? [new(4, 6), new(8, 10), new(12, 6)] : [new(6, 4), new(10, 8), new(6, 12)];
        _header.Background = SettingsParts.Brush(row.IsOpen ? "Ag1ControlDisabledBrush" : "Ag1TransparentBrush");
        _panel.Background = SettingsParts.Brush("Ag1ControlDisabledBrush");
        _panel.Visibility = row.IsOpen ? Visibility.Visible : Visibility.Collapsed;

        // A field being typed in keeps what is typed; one not focused shows what the Host holds.
        if (_nameField.FocusState == FocusState.Unfocused && !string.Equals(_nameField.Text, row.NameText, StringComparison.Ordinal))
        {
            _nameField.Text = row.NameText;
        }

        if (_descriptionField.FocusState == FocusState.Unfocused && !string.Equals(_descriptionField.Text, row.DescriptionText, StringComparison.Ordinal))
        {
            _descriptionField.Text = row.DescriptionText;
        }

        bool can = _page.CanChange && !row.IsBusy;
        _nameField.IsEnabled = _descriptionField.IsEnabled = _page.CanChange;
        _default.IsEnabled = _remove.IsEnabled = _keep.IsEnabled = can;
        _default.Visibility = row.IsDefault ? Visibility.Collapsed : Visibility.Visible;
        _isDefault.Visibility = row.IsDefault ? Visibility.Visible : Visibility.Collapsed;
        _remove.Content = row.IsRemoving ? "Remove it" : "Remove";
        _keep.Visibility = row.IsRemoving ? Visibility.Visible : Visibility.Collapsed;
        _removeWords.Text = row.IsRemoving ? row.RemoveWords : string.Empty;
        _removeWords.Visibility = row.IsRemoving ? Visibility.Visible : Visibility.Collapsed;
        AutomationProperties.SetName(_remove, row.IsRemoving ? "Remove " + row.Name + " now" : "Remove " + row.Name + "; asks first");
        AutomationProperties.SetName(_header, row.AccessibleName);

        _facts.Children.Clear();
        if (row.HasCommand)
        {
            _facts.Children.Add(SettingsParts.Fact("Command", row.Command, row.AutomationId + ".command", code: true));
            return;
        }

        _facts.Children.Add(SettingsParts.Fact("Folder", row.Body.Folder, row.AutomationId + ".folder", code: true));
        _facts.Children.Add(SettingsParts.Fact("Build", row.Build, row.AutomationId + ".build"));
    }
}
