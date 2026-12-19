using System.ComponentModel;
using Ag1.Desktop.Presentation.Pages;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Documents;
using Microsoft.UI.Xaml.Shapes;

namespace Ag1.Desktop.Views.Settings;

/// <summary>
/// One MCP server of Connections → MCP servers: a 60 px row that opens in place, a chevron, its name, a quiet line of how it runs (said
/// plainly, with the outline mark, when it is turned off), its tools' count at the right in tabular figures. Opened, on the raised fill: what runs and what it
/// may reach, its tools, Test and its result in words (a failure plainly, with the outline mark) (and the folder a program is tested in when there are several), its error
/// output in mono, selectable, newest last, and Remove, which asks first.
/// </summary>
internal sealed class McpServerRowView : UserControl
{
    private readonly McpServerRow _row;
    private readonly McpServersViewModel _page;
    private readonly Button _header = new() { Style = SettingsParts.Style("Ag1SettingsRow") };
    private readonly Polyline _chevron = new() { Width = 16, Height = 16, Stroke = SettingsParts.Brush("Ag1SubtleForegroundBrush"), StrokeThickness = 1.2, VerticalAlignment = VerticalAlignment.Center };
    private readonly TextBlock _name = new() { Style = SettingsParts.Style("Ag1SettingsName") };
    private readonly StateLine _line = new(new TextBlock { Style = SettingsParts.Style("Ag1SettingsLine") });
    private readonly TextBlock _count = new() { Style = SettingsParts.Style("Ag1SettingsLine"), VerticalAlignment = VerticalAlignment.Center };
    private readonly StackPanel _panel = new() { Spacing = 16, Padding = new Thickness(88, 4, 16, 16) };
    private readonly McpCatalogViewModel? _catalog;
    private Border? _tile;
    private readonly StackPanel _facts = new() { Spacing = 0 };
    private readonly StackPanel _tools = new() { Spacing = 4 };
    private readonly Button _test = new() { Style = SettingsParts.Style("Ag1SettingsButton"), Content = "Test" };
    private bool _showingFolders;
    private readonly ComboBox _folder = new() { PlaceholderText = "Choose a folder", Style = SettingsParts.Style("Ag1SettingsComboBox"), MinWidth = 160 };
    private readonly TextBlock _testWords = new() { Style = SettingsParts.Style("Ag1TextInterface"), TextWrapping = TextWrapping.Wrap, VerticalAlignment = VerticalAlignment.Center };
    private readonly StateLine _testLine;
    private readonly TextBlock _errorWords = new() { Style = SettingsParts.Style("Ag1SettingsHelp"), TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0) };
    private readonly TextBlock _errors = new() { Style = SettingsParts.Style("Ag1TextCodeSmall"), IsTextSelectionEnabled = true, TextWrapping = TextWrapping.Wrap };
    private readonly Border _errorBox;
    private readonly Button _readAgain = new() { Style = SettingsParts.Style("Ag1SettingsQuiet"), Content = "Read again" };
    private readonly Button _remove = new() { Style = SettingsParts.Style("Ag1SettingsQuiet"), Content = "Remove" };
    private readonly Button _keep = new() { Style = SettingsParts.Style("Ag1SettingsQuiet"), Content = "Keep it" };
    private readonly TextBlock _removeWords = new() { Style = SettingsParts.Style("Ag1SettingsHelp"), TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0) };
    private readonly StackPanel _testPart = new() { Spacing = 8 };
    private readonly StackPanel _errorPart = new() { Spacing = 4 };

    public McpServerRowView(McpServerRow row, McpServersViewModel page, McpCatalogViewModel? catalog = null)
    {
        ArgumentNullException.ThrowIfNull(row);
        ArgumentNullException.ThrowIfNull(page);
        (_row, _page, _catalog) = (row, page, catalog);
        _header.Content = Head();
        _header.Click += (_, _) => Faults.Run(() => _page.ToggleAsync(_row, CancellationToken.None));
        AutomationProperties.SetAutomationId(_header, row.AutomationId);

        var test = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 12 };
        test.Children.Add(_test);
        test.Children.Add(_folder);
        _testLine = new StateLine(_testWords);
        _testPart.Children.Add(test);
        _testPart.Children.Add(_testLine);
        _test.Click += (_, _) => Faults.Run(() => _page.TestAsync(_row, CancellationToken.None));
        _folder.SelectionChanged += (_, _) =>
        {
            if (!_showingFolders && _folder.SelectedIndex >= 0)
            {
                _row.FolderIndex = _folder.SelectedIndex;
            }
        };
        AutomationProperties.SetAutomationId(_test, row.AutomationId + ".test");
        AutomationProperties.SetName(_test, "Test " + row.Name + ": start it apart from any session and list its tools");
        AutomationProperties.SetAutomationId(_folder, row.AutomationId + ".folder");
        AutomationProperties.SetName(_folder, "The folder " + row.Name + " is tested in");
        AutomationProperties.SetAutomationId(_testWords, row.AutomationId + ".result");
        AutomationProperties.SetLiveSetting(_testWords, Microsoft.UI.Xaml.Automation.Peers.AutomationLiveSetting.Polite);

        _errorBox = ErrorPart();

        var actions = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, HorizontalAlignment = HorizontalAlignment.Right };
        if (catalog is not null && page.CanChange)
        {
            McpSwitchParts.Add(actions, row, catalog);
        }

        actions.Children.Add(_keep);
        actions.Children.Add(_remove);
        _remove.Click += (_, _) => Faults.Run(() => _page.RemoveAsync(_row, CancellationToken.None));
        _keep.Click += (_, _) => _row.IsRemoving = false;
        AutomationProperties.SetAutomationId(_remove, row.AutomationId + ".remove");
        AutomationProperties.SetAutomationId(_keep, row.AutomationId + ".keep");

        _panel.Children.Add(_facts);
        _panel.Children.Add(_tools);
        _panel.Children.Add(_testPart);
        _panel.Children.Add(_errorPart);
        _panel.Children.Add(actions);
        _panel.Children.Add(_removeWords);
        _panel.Background = SettingsParts.Brush("Ag1ControlDisabledBrush");

        var whole = new StackPanel();
        whole.Children.Add(_header);
        whole.Children.Add(_panel);
        Content = whole;
        row.PropertyChanged += OnRowChanged;
        page.PropertyChanged += OnPageChanged;
        if (catalog is not null)
        {
            catalog.Logos.Arrived += OnLogo;
        }

        Unloaded += (_, _) =>
        {
            row.PropertyChanged -= OnRowChanged;
            page.PropertyChanged -= OnPageChanged;
            if (catalog is not null)
            {
                catalog.Logos.Arrived -= OnLogo;
            }
        };
        Show();
    }

    /// <summary>The error output's part: its label with Read again, where it comes from, and the text in mono, newest last.</summary>
    private Border ErrorPart()
    {
        var box = new Border
        {
            BorderBrush = SettingsParts.Brush("Ag1FaintBorderBrush"),
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(6),
            Background = SettingsParts.Brush("Ag1ControlBrush"),
            Padding = new Thickness(16, 8, 16, 8),
            Child = new ScrollViewer { Content = _errors, MaxHeight = 200, HorizontalScrollMode = ScrollMode.Disabled },
        };
        AutomationProperties.SetAutomationId(_errors, _row.AutomationId + ".errors");
        AutomationProperties.SetName(_errors, "Error output of " + _row.Name);
        var errorHead = new Grid();
        errorHead.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        errorHead.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        errorHead.Children.Add(new TextBlock { Text = "Error output", Style = SettingsParts.Style("Ag1SettingsSmallLabel"), VerticalAlignment = VerticalAlignment.Center });
        Grid.SetColumn(_readAgain, 1);
        errorHead.Children.Add(_readAgain);
        _readAgain.Click += (_, _) => Faults.Run(() => _page.ReadErrorsAsync(_row, CancellationToken.None));
        AutomationProperties.SetAutomationId(_readAgain, _row.AutomationId + ".errors.read");
        AutomationProperties.SetName(_readAgain, "Read the error output of " + _row.Name + " again");
        _errorPart.Children.Add(errorHead);
        _errorPart.Children.Add(_errorWords);
        _errorPart.Children.Add(box);
        return box;
    }

    private Grid Head()
    {
        var head = new Grid { ColumnSpacing = 12 };
        head.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(16) });
        head.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        head.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        head.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        head.Children.Add(_chevron);

        // Its logo when it was added from the directory (D-P8-56), its initials until then and otherwise, in the directory's tile.
        _tile = McpLogoTile.Make(_row.Initials, _catalog?.Logos.Of(_row.Body.CatalogId));
        Grid.SetColumn(_tile, 1);
        head.Children.Add(_tile);
        Loaded += (_, _) => _catalog?.Logos.Want(_row.Body.CatalogId, McpLogoTile.ThemeOf(this));
        var words = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
        words.Children.Add(_name);
        words.Children.Add(_line);
        Grid.SetColumn(words, 2);
        head.Children.Add(words);
        Typography.SetNumeralAlignment(_count, FontNumeralAlignment.Tabular);
        Grid.SetColumn(_count, 3);
        head.Children.Add(_count);
        return head;
    }

    private void OnRowChanged(object? sender, PropertyChangedEventArgs args)
    {
        DispatcherQueue.TryEnqueue(Show);
        if (args.PropertyName is nameof(McpServerRow.IsOpen) or nameof(McpServerRow.IsRemoving))
        {
            // Expanding a server near the bottom of Settings should expose its details. The
            // removal question belongs beside the active buttons even on a short display.
            DispatcherQueue.TryEnqueue(Microsoft.UI.Dispatching.DispatcherQueuePriority.Low, () =>
            {
                if (IsLoaded && _row.IsOpen)
                {
                    if (_row.IsRemoving)
                    {
                        _removeWords.StartBringIntoView(new BringIntoViewOptions { AnimationDesired = false });
                    }
                    else if (args.PropertyName is nameof(McpServerRow.IsOpen))
                    {
                        _header.StartBringIntoView(new BringIntoViewOptions { VerticalAlignmentRatio = 0, AnimationDesired = false });
                    }
                }
            });
        }
    }

    private void OnLogo(object? sender, EventArgs args)
    {
        if (_tile is not null && _catalog?.Logos.Of(_row.Body.CatalogId) is { } logo)
        {
            McpLogoTile.Show(_tile, _row.Initials, logo);
        }
    }

    private void OnPageChanged(object? sender, PropertyChangedEventArgs args)
    {
        if (args.PropertyName is nameof(McpServersViewModel.Folders))
        {
            DispatcherQueue.TryEnqueue(Show);
        }
    }

    private void Show()
    {
        McpServerRow row = _row;
        _name.Text = row.Name;
        SettingsParts.Dotted(_line.Words, row.Line);
        _line.Show(row.IsOn ? StateTone.None : StateTone.Problem);
        _count.Text = row.Count;
        _chevron.Points = row.IsOpen ? [new(4, 6), new(8, 10), new(12, 6)] : [new(6, 4), new(10, 8), new(6, 12)];
        _header.Background = SettingsParts.Brush(row.IsOpen ? "Ag1ControlDisabledBrush" : "Ag1TransparentBrush");
        _panel.Visibility = row.IsOpen ? Visibility.Visible : Visibility.Collapsed;
        AutomationProperties.SetName(_header, row.AccessibleName);
        if (!row.IsOpen)
        {
            return;
        }

        ShowFacts();
        ShowTools();

        bool canTest = _page.TestBlock(row) is null;
        _testPart.Visibility = row.IsOn ? Visibility.Visible : Visibility.Collapsed;
        _test.IsEnabled = canTest && !row.IsTesting;
        _test.Content = row.IsTesting ? "Testing…" : row.LastTest is null ? "Test" : "Test again";
        IReadOnlyList<string> folders = _page.FolderNames;
        _folder.Visibility = row.IsProgram && (folders.Count > 1 || (folders.Count == 1 && row.FolderIndex < 0)) ? Visibility.Visible : Visibility.Collapsed;
        _showingFolders = true;
        try
        {
            if (!ReferenceEquals(_folder.ItemsSource, folders))
            {
                _folder.ItemsSource = folders;
            }

            _folder.SelectedIndex = row.FolderIndex >= 0 && row.FolderIndex < folders.Count ? row.FolderIndex : -1;
        }
        finally
        {
            _showingFolders = false;
        }

        _folder.IsEnabled = _page.CanChange && row.IsOn && !row.IsTesting;
        string words = row.TestWords.Length > 0 ? row.TestWords
            : _page.TestBlock(row) is { } blocked ? blocked
            : row.IsProgram && folders.Count == 1 ? "Starts it in " + folders[0] + " apart from any session, lists its tools, and stops it."
            : "Starts it apart from any session, lists its tools, and stops it.";
        _testWords.Text = words;
        _testLine.Show(row.TestTone);
        if (row.TestTone != StateTone.Problem)
        {
            _testWords.Foreground = SettingsParts.Brush(row.TestWords.Length > 0 && !row.IsTesting ? "Ag1MutedForegroundBrush" : "Ag1SubtleForegroundBrush");
        }

        _errorPart.Visibility = row.IsOn && _page.CanChange ? Visibility.Visible : Visibility.Collapsed;
        _errors.Text = row.ErrorText;
        _errorBox.Visibility = row.ErrorText.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
        _errorWords.Text = row.IsReading && row.LiveErrors is null ? "Reading…" : row.ErrorWords;
        _readAgain.IsEnabled = !row.IsReading;

        _remove.Visibility = row.IsOn ? Visibility.Visible : Visibility.Collapsed;
        _remove.IsEnabled = _page.CanChange;
        _remove.Content = row.IsRemoving ? "Remove it" : "Remove";
        _keep.Visibility = row.IsRemoving ? Visibility.Visible : Visibility.Collapsed;
        _removeWords.Text = row.IsRemoving ? row.Name + " stops wherever it runs and its tools leave every session. To use it again, add it again." : string.Empty;
        _removeWords.Visibility = row.IsRemoving ? Visibility.Visible : Visibility.Collapsed;
        AutomationProperties.SetName(_remove, row.IsRemoving ? "Remove " + row.Name + " now" : "Remove " + row.Name + "; asks first");
    }

    private void ShowFacts()
    {
        McpServerRow row = _row;
        _facts.Children.Clear();
        if (row.Command.Length > 0)
        {
            _facts.Children.Add(SettingsParts.Fact(row.IsProgram ? "Runs" : "Address", row.Command, row.AutomationId + ".runs", code: true));
        }

        if (row.Reach.Length > 0)
        {
            _facts.Children.Add(SettingsParts.Fact("Can reach", row.Reach, row.AutomationId + ".reach"));
        }

        _facts.Children.Add(SettingsParts.Fact("Now", row.IsOn ? row.InUse : "Turned off: removed, or changed since you added it. Add it again to use it.", row.AutomationId + ".now"));
    }

    private void ShowTools()
    {
        _tools.Children.Clear();
        _tools.Children.Add(new TextBlock { Text = "Tools", Style = SettingsParts.Style("Ag1SettingsSmallLabel") });
        IReadOnlyList<McpToolLine> tools = _row.Tools;
        if (tools.Count == 0)
        {
            _tools.Children.Add(new TextBlock
            {
                Text = _row.LastTest is { Ok: true } ? "It offers no tools." : "None approved yet. Test lists the tools it offers.",
                Style = SettingsParts.Style("Ag1SettingsHelp"),
                Margin = new Thickness(0),
                TextWrapping = TextWrapping.Wrap,
            });
            return;
        }

        foreach (McpToolLine tool in tools)
        {
            var line = new Grid { ColumnSpacing = 16, MinHeight = 24 };
            line.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(160) });
            line.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            line.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            if (tool.Approvable && _page.CanChange && _row.IsOn)
            {
                // Approved here, in the app: the Host asks in the approval sheet first (2026-12-03).
                var approve = new Button { Style = SettingsParts.Style("Ag1SettingsQuiet"), Content = "Approve", IsEnabled = !_row.IsTesting && _page.TestBlock(_row) is null, VerticalAlignment = VerticalAlignment.Center };
                AutomationProperties.SetAutomationId(approve, tool.ApproveId(_row.Name));
                AutomationProperties.SetName(approve, "Approve " + tool.Name + ": the agent may use it, and asks you each time");
                approve.Click += (_, _) => Faults.Run(() => _page.ApproveAsync(_row, tool, CancellationToken.None));
                Grid.SetColumn(approve, 2);
                line.Children.Add(approve);
            }

            line.Children.Add(new TextBlock { Text = tool.Name, Style = SettingsParts.Style("Ag1TextCode"), TextTrimming = TextTrimming.CharacterEllipsis, VerticalAlignment = VerticalAlignment.Center, IsTextSelectionEnabled = true });
            var words = new TextBlock { Text = tool.Words, Style = SettingsParts.Style("Ag1TextInterface"), Foreground = SettingsParts.Brush(tool.Ready ? "Ag1MutedForegroundBrush" : "Ag1SubtleForegroundBrush"), TextWrapping = TextWrapping.Wrap, VerticalAlignment = VerticalAlignment.Center };
            Grid.SetColumn(words, 1);
            line.Children.Add(words);
            AutomationProperties.SetName(line, tool.Name + ": " + tool.Words);
            _tools.Children.Add(line);
        }

        if (tools.Any(static tool => !tool.Ready))
        {
            _tools.Children.Add(new TextBlock
            {
                Text = "The agent uses only the tools you approve. Approving one asks you to confirm, then the agent may use it and asks you each time.",
                Style = SettingsParts.Style("Ag1SettingsHelp"),
                Margin = new Thickness(0, 4, 0, 0),
                TextWrapping = TextWrapping.Wrap,
            });
        }
    }
}
