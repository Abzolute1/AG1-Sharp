using System.Globalization;
using Ag1.Desktop.Presentation.Pages;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;

namespace Ag1.Desktop.Views.Settings;

/// <summary>
/// MCP servers (the v13 board): the page's muted line, then two tabs under it, "Installed" with its count (the servers added, each to
/// open, test, turn off or on, update and remove) and "Discover" (the directory, <see cref="McpDirectoryView"/>); "Add manually" at the
/// title. Discover is shown first while nothing is added.
/// </summary>
internal sealed class McpPageView : UserControl, ISettingsTopicView
{
    private readonly McpServersView _installed = new();
    private readonly McpDirectoryView _directory = new();
    private readonly Button _installedTab;
    private readonly Button _discoverTab;
    private ShellContext? _context;
    private bool _discover;
    private bool _chosen;

    public McpPageView()
    {
        _installedTab = Tab("Installed", "mcp.tab.installed");
        _discoverTab = Tab("Discover", "mcp.tab.discover");
        _installedTab.Click += (_, _) => Choose(discover: false);
        _discoverTab.Click += (_, _) => Choose(discover: true);
        var tabs = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 16 };
        tabs.Children.Add(_installedTab);
        tabs.Children.Add(_discoverTab);
        AutomationProperties.SetName(tabs, "Installed or discover");
        var strip = new Border { BorderBrush = SettingsParts.Brush("Ag1FaintBorderBrush"), BorderThickness = new Thickness(0, 0, 0, 1), Margin = new Thickness(0, 16, 0, 0), Child = tabs };
        var page = new StackPanel();
        page.Children.Add(SettingsParts.Lead("Extra tools for the agent. Pick one from the directory, or add your own."));
        page.Children.Add(strip);
        page.Children.Add(_installed);
        page.Children.Add(_directory);
        Content = page;
        _installed.Listed += (_, _) => ShowTabs();
        if (_installed.TitleActions is Button manual)
        {
            manual.Click += (_, _) => Choose(discover: false);
        }

        _installed.Loaded += (_, _) => DropLead(_installed);
        Choose(discover: false);
        _chosen = false;
    }

    public FrameworkElement View => this;

    public UIElement? TitleActions => _installed.TitleActions;

    public bool NeedsHost => true;

    public void Attach(ShellContext context)
    {
        ArgumentNullException.ThrowIfNull(context);
        _context = context;
        _installed.Attach(context);
        context.Shell.PropertyChanged += (_, args) =>
        {
            if (string.Equals(args.PropertyName, nameof(Presentation.Shell.ShellViewModel.Settings), StringComparison.Ordinal))
            {
                Follow();
            }
        };
        Follow();
    }

    public async Task ShowAsync(string page)
    {
        Follow();
        await _installed.ShowAsync(page).ConfigureAwait(true);
        if (!_chosen)
        {
            Choose(discover: _installed.Count == 0);
        }

        if (Catalog() is { } catalog)
        {
            await catalog.LoadAsync(CancellationToken.None).ConfigureAwait(true);
            UpdateIfDiscover();
        }
    }

    public void Left()
    {
        _installed.Left();
        Catalog()?.Close();
    }

    private McpCatalogViewModel? Catalog() => _context?.Shell.Settings?.Page(static (calls, ui) => new McpCatalogViewModel(calls, ui));

    private void Follow()
    {
        McpCatalogViewModel? catalog = Catalog();
        _installed.Catalog = catalog;
        _directory.Follow(catalog);
    }

    private void Choose(bool discover)
    {
        (_discover, _chosen) = (discover, true);
        _installed.Visibility = discover ? Visibility.Collapsed : Visibility.Visible;
        _directory.Visibility = discover ? Visibility.Visible : Visibility.Collapsed;
        ShowTabs();
        UpdateIfDiscover();
    }

    /// <summary>
    /// Opening Discover is the ask (D-P8-55): the Host reads the registry in the background when its copy is the shipped one or a day old,
    /// the rows staying usable; it decides, so that showing the tab again asks nothing more of the registry.
    /// </summary>
    private void UpdateIfDiscover()
    {
        if (_discover && Catalog() is { IsFailed: false } catalog)
        {
            Faults.Run(() => catalog.UpdateIfStaleAsync(CancellationToken.None));
        }
    }

    private void ShowTabs()
    {
        Mark(_installedTab, !_discover, "Installed", _installed.Count);
        Mark(_discoverTab, _discover, "Discover", null);
    }

    private static Button Tab(string words, string automationId)
    {
        var tab = new Button { Style = SettingsParts.Style("Ag1SettingsQuiet"), Padding = new Thickness(0), Height = 32, CornerRadius = new CornerRadius(0), Tag = SettingsParts.SettingMark + words };
        AutomationProperties.SetAutomationId(tab, automationId);
        AutomationProperties.SetName(tab, words);
        return tab;
    }

    /// <summary>The shown tab: its words in the foreground's medium weight over a 2 px rule; the other quiet.</summary>
    private static void Mark(Button tab, bool shown, string words, int? count)
    {
        var text = new TextBlock { Style = SettingsParts.Style(shown ? "Ag1TextInterfaceMedium" : "Ag1TextInterface"), Foreground = SettingsParts.Brush(shown ? "Ag1ForegroundBrush" : "Ag1MutedForegroundBrush") };
        text.Inlines.Add(new Microsoft.UI.Xaml.Documents.Run { Text = words });
        if (count is > 0)
        {
            text.Inlines.Add(new Microsoft.UI.Xaml.Documents.Run { Text = " " + count.Value.ToString(CultureInfo.InvariantCulture), Foreground = SettingsParts.Brush("Ag1SubtleForegroundBrush") });
        }

        tab.Content = new Border { BorderBrush = SettingsParts.Brush(shown ? "Ag1ForegroundBrush" : "Ag1TransparentBrush"), BorderThickness = new Thickness(0, 0, 0, 2), Padding = new Thickness(0, 4, 0, 4), Child = text };
        AutomationProperties.SetItemStatus(tab, shown ? "shown" : string.Empty);
    }

    /// <summary>The servers' own muted line is left out: the page has one already.</summary>
    private static void DropLead(DependencyObject root)
    {
        if (root is FrameworkElement { } view && FindLead(view) is { } lead)
        {
            lead.Visibility = Visibility.Collapsed;
        }
    }

    private static TextBlock? FindLead(DependencyObject root)
    {
        Style lead = SettingsParts.Style("Ag1SettingsLead");
        for (int index = 0; index < Microsoft.UI.Xaml.Media.VisualTreeHelper.GetChildrenCount(root); index++)
        {
            DependencyObject child = Microsoft.UI.Xaml.Media.VisualTreeHelper.GetChild(root, index);
            if (child is TextBlock text && ReferenceEquals(text.Style, lead))
            {
                return text;
            }

            if (FindLead(child) is { } inner)
            {
                return inner;
            }
        }

        return null;
    }
}
