using System.ComponentModel;
using Ag1.Contracts.Ipc;
using Ag1.Desktop.Presentation.Pages;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;

namespace Ag1.Desktop.Views.Settings;

/// <summary>
/// MCP servers → Discover (the v13 board; the owner's "an entire searchable catalog where I can just pick and choose"): the directory's
/// group label with its size and where and when it was read (or that it is being updated), one panel holding the search, the category and
/// "read the directory again", then each server: its logo (its initials until the logo arrives, in the same tile, D-P8-56), its name with
/// who publishes it and how it runs, one line of what it does, and Add (or "Added"). Add opens the review in place
/// (<see cref="McpReviewPart"/>): nothing connects until the owner adds it. "Show N more" below appends the next page's rows to those
/// built; only a new search, category or review builds the rows again, so that no step builds more than a page at once.
/// </summary>
internal sealed class McpDirectoryView : UserControl
{
    private readonly StackPanel _page = new();
    private readonly Border _label = SettingsParts.Heading("Directory");
    private readonly StackPanel _rows = new();
    private readonly ContentPresenter _category = new();
    private readonly Button _refresh;
    private readonly Button _more = new() { Style = SettingsParts.Style("Ag1SettingsQuiet"), Margin = new Thickness(0, 8, 0, 0) };
    private readonly TextBlock _note = new() { Style = SettingsParts.Style("Ag1TextInterface"), TextWrapping = TextWrapping.Wrap, Margin = new Thickness(8, 12, 8, 0), Visibility = Visibility.Collapsed };
    private readonly List<McpCatalogEntryBody> _built = [];
    private readonly Dictionary<string, (Border Tile, string Initials)> _tiles = new(StringComparer.OrdinalIgnoreCase);
    private McpCatalogViewModel? _model;
    private string? _builtOpen;
    private bool _builtBlank;
    private string _query = string.Empty;
    private bool _pending;

    public McpDirectoryView()
    {
        Border search = SettingsControls.Search("Search by name, publisher or what it does", words =>
        {
            _query = words;
            if (_model is { } model)
            {
                Faults.Run(() => model.SearchAsync(words, model.Category, CancellationToken.None));
            }
        }, "mcp.catalog.search", out _);
        _refresh = new Button { Style = SettingsParts.Style("Ag1IconButton"), Content = SettingsNav.Icon("M13,8 A5,5 0 1 1 11.5,4.4 M13,3 V5.6 H10.4", 14) };
        AutomationProperties.SetAutomationId(_refresh, "mcp.catalog.refresh");
        AutomationProperties.SetName(_refresh, "Read the directory again from the MCP registry");
        ToolTipService.SetToolTip(_refresh, "Read the directory again");
        _refresh.Click += (_, _) => Faults.Run(() => _model?.RefreshAsync(CancellationToken.None) ?? Task.CompletedTask);
        var bar = new Grid { ColumnSpacing = 8, Padding = new Thickness(16, 12, 16, 12) };
        bar.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        bar.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        bar.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        bar.Children.Add(search);
        Grid.SetColumn(_category, 1);
        bar.Children.Add(_category);
        Grid.SetColumn(_refresh, 2);
        bar.Children.Add(_refresh);
        var panel = new StackPanel();
        panel.Children.Add(bar);
        panel.Children.Add(new Border { Style = SettingsParts.Style("Ag1SettingsRule") });
        panel.Children.Add(_rows);
        _page.Children.Add(_note);
        _page.Children.Add(_label);
        _page.Children.Add(new Border { Style = SettingsParts.Style("Ag1SettingsList"), Child = panel });
        _page.Children.Add(_more);
        AutomationProperties.SetAutomationId(_more, "mcp.catalog.more");
        AutomationProperties.SetLiveSetting(_note, Microsoft.UI.Xaml.Automation.Peers.AutomationLiveSetting.Polite);
        AutomationProperties.SetAutomationId(_note, "mcp.catalog.note");
        AutomationProperties.SetAutomationId(_label, "mcp.catalog.source");
        AutomationProperties.SetLiveSetting(_label, Microsoft.UI.Xaml.Automation.Peers.AutomationLiveSetting.Polite);
        _more.Click += (_, _) => Faults.Run(() => _model?.MoreAsync(CancellationToken.None) ?? Task.CompletedTask);
        ActualThemeChanged += (_, _) => Rebuild();
        Content = _page;
    }

    /// <summary>Shows <paramref name="model"/>, following its changes; the search's words stay as typed.</summary>
    public void Follow(McpCatalogViewModel? model)
    {
        if (ReferenceEquals(model, _model))
        {
            return;
        }

        if (_model is { } old)
        {
            old.PropertyChanged -= OnChanged;
            old.Entries.CollectionChanged -= OnEntries;
            old.Logos.Arrived -= OnLogo;
        }

        _model = model;
        if (model is not null)
        {
            model.PropertyChanged += OnChanged;
            model.Entries.CollectionChanged += OnEntries;
            model.Logos.Arrived += OnLogo;
        }

        Rebuild();
    }

    private void OnEntries(object? sender, System.Collections.Specialized.NotifyCollectionChangedEventArgs args) => Later();

    private void OnChanged(object? sender, PropertyChangedEventArgs args) => DispatcherQueue.TryEnqueue(() =>
    {
        if (args.PropertyName is nameof(McpCatalogViewModel.Note) or nameof(McpCatalogViewModel.IsBusy) or nameof(McpCatalogViewModel.IsUpdating))
        {
            ShowNote();
        }

        if (args.PropertyName is nameof(McpCatalogViewModel.SourceLine) or nameof(McpCatalogViewModel.IsUpdating))
        {
            ShowLabel();
        }
        else if (args.PropertyName is nameof(McpCatalogViewModel.Open) or nameof(McpCatalogViewModel.Categories) or nameof(McpCatalogViewModel.State))
        {
            Later();
        }
    });

    /// <summary>A logo arrived: the tiles of the rows built that have one now show it.</summary>
    private void OnLogo(object? sender, EventArgs args)
    {
        if (_model is not { } model)
        {
            return;
        }

        foreach ((string id, (Border tile, string initials)) in _tiles)
        {
            if (model.Logos.Of(id) is { } logo)
            {
                McpLogoTile.Show(tile, initials, logo);
            }
        }
    }

    /// <summary>Shows the model once the UI thread's current work is done; many changes in a row show once.</summary>
    private void Later()
    {
        if (_pending)
        {
            return;
        }

        _pending = true;
        _ = DispatcherQueue.TryEnqueue(() =>
        {
            _pending = false;
            Show();
        });
    }

    private void ShowNote()
    {
        _note.Text = _model?.Note ?? string.Empty;
        _note.Visibility = _note.Text.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
        _refresh.IsEnabled = _model is { CanChange: true, IsBusy: false, IsUpdating: false };
    }

    private void ShowLabel() => ((TextBlock)_label.Child).Text = _model?.SourceLine ?? "Directory";

    /// <summary>Builds every row again, as a new model or a new colour scheme needs.</summary>
    private void Rebuild()
    {
        _built.Clear();
        _rows.Children.Clear();
        _tiles.Clear();
        Later();
    }

    private void Show()
    {
        ShowNote();
        ShowLabel();
        if (_model is not { } model)
        {
            _rows.Children.Clear();
            return;
        }

        _category.Content = Categories(model);
        _more.Content = model.MoreWords;
        _more.Visibility = model.MoreWords.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
        if (model.IsLoading || model.IsFailed)
        {
            _rows.Children.Clear();
            _built.Clear();
            _tiles.Clear();
            _builtBlank = false;
            _rows.Children.Add(model.IsLoading ? SettingsStates.Loading("Reading the directory…") : SettingsStates.Failed(model.Problem, () => Faults.Run(() => model.LoadAsync(CancellationToken.None))));
            return;
        }

        bool same = !_builtBlank && string.Equals(_builtOpen, model.Open?.Entry.Id, StringComparison.Ordinal) && _built.Count <= model.Entries.Count
            && _built.Select((entry, at) => ReferenceEquals(entry, model.Entries[at])).All(static kept => kept);
        if (!same)
        {
            _rows.Children.Clear();
            _built.Clear();
            _tiles.Clear();
        }

        _builtOpen = model.Open?.Entry.Id;
        _builtBlank = false;
        string theme = McpLogoTile.ThemeOf(this);
        foreach (McpCatalogEntryBody entry in model.Entries.Skip(_built.Count).ToList())
        {
            if (_rows.Children.Count > 0)
            {
                _rows.Children.Add(new Border { Style = SettingsParts.Style("Ag1SettingsRule") });
            }

            _rows.Children.Add(Row(model, entry, theme));
            _built.Add(entry);
            if (string.Equals(model.Open?.Entry.Id, entry.Id, StringComparison.Ordinal))
            {
                _rows.Children.Add(McpReviewPart.Make(model, model.Open!));
            }
        }

        if (_rows.Children.Count == 0)
        {
            var none = new TextBlock { Text = _query.Trim().Length > 0 ? "No server matches these words." : "No server is in this category yet.", Style = SettingsParts.Style("Ag1SettingsLine"), TextWrapping = TextWrapping.Wrap, Margin = new Thickness(16, 12, 16, 12) };
            _rows.Children.Add(none);
            _builtBlank = true;
        }
    }

    private static Button Categories(McpCatalogViewModel model)
    {
        IReadOnlyList<McpCatalogCategoryBody> categories = model.Categories.Count > 0 ? model.Categories : [new McpCatalogCategoryBody(McpCatalogCategories.All, "All servers", 0)];
        int at = Math.Max(0, categories.ToList().FindIndex(category => string.Equals(category.Id, model.Category, StringComparison.Ordinal)));
        return SettingsControls.Dropdown(
            [.. categories.Select(static category => category.Count > 0 ? category.Label + " (" + category.Count.ToString("N0", System.Globalization.CultureInfo.InvariantCulture) + ")" : category.Label)],
            at,
            index => Faults.Run(() => model.SearchAsync(model.Query, categories[index].Id, CancellationToken.None)),
            200,
            "mcp.catalog.category",
            "Category");
    }

    /// <summary>One server of the directory: its logo or initials, its name and who publishes it, what it does, and Add or "Added".</summary>
    private Grid Row(McpCatalogViewModel model, McpCatalogEntryBody entry, string theme)
    {
        var row = new Grid { ColumnSpacing = 12, Padding = new Thickness(16, 12, 16, 12), Tag = SettingsParts.SettingMark + entry.Name };
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        Border tile = McpLogoTile.Make(entry.Initials, model.Logos.Of(entry.Id));
        _tiles[entry.Id] = (tile, entry.Initials);
        model.Logos.Want(entry.Id, theme);
        row.Children.Add(tile);
        var name = new TextBlock { Style = SettingsParts.Style("Ag1SettingsName"), TextWrapping = TextWrapping.NoWrap, TextTrimming = TextTrimming.CharacterEllipsis };
        name.Inlines.Add(new Microsoft.UI.Xaml.Documents.Run { Text = entry.Name + "  " });
        var meta = new Microsoft.UI.Xaml.Documents.Span { Foreground = SettingsParts.Brush("Ag1SubtleForegroundBrush"), FontWeight = Microsoft.UI.Text.FontWeights.Normal, FontFamily = (Microsoft.UI.Xaml.Media.FontFamily)Application.Current.Resources["Ag1InterfaceFont"] };
        meta.Inlines.Add(new Microsoft.UI.Xaml.Documents.Run { Text = string.Join(" · ", McpCatalogViewModel.Meta(entry).Where(static part => part.Length > 0)) });
        name.Inlines.Add(meta);
        var words = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
        words.Children.Add(name);
        words.Children.Add(new TextBlock { Text = entry.Description, Style = SettingsParts.Style("Ag1SettingsLine") });
        Grid.SetColumn(words, 1);
        row.Children.Add(words);
        FrameworkElement end;
        if (entry.Installed is { } installed)
        {
            end = new TextBlock { Text = "Added", Style = SettingsParts.Style("Ag1SettingsLine"), VerticalAlignment = VerticalAlignment.Center };
            AutomationProperties.SetName(end, entry.Name + " is added as " + installed);
        }
        else
        {
            bool open = string.Equals(model.Open?.Entry.Id, entry.Id, StringComparison.Ordinal);
            var add = new Button { Style = SettingsParts.Style(open ? "Ag1SettingsQuiet" : "Ag1SettingsButton"), Content = open ? "Close" : "Add", IsEnabled = model.CanChange };
            AutomationProperties.SetAutomationId(add, "mcp.catalog.add." + entry.Id);
            AutomationProperties.SetName(add, open ? "Close the review of " + entry.Name : "Add " + entry.Name + ": review how it connects first");
            add.Click += (_, _) => Faults.Run(() => model.ReviewAsync(entry, CancellationToken.None));
            end = add;
        }

        end.VerticalAlignment = VerticalAlignment.Center;
        Grid.SetColumn(end, 2);
        row.Children.Add(end);
        AutomationProperties.SetName(row, entry.Name + ", " + string.Join(", ", McpCatalogViewModel.Meta(entry).Where(static part => part.Length > 0)) + ". " + entry.Description);
        return row;
    }
}
