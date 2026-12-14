using Ag1.Desktop.Menus;
using Ag1.Desktop.Presentation.Design;
using Ag1.Desktop.Presentation.Shell;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.UI.Xaml.Input;

namespace Ag1.Desktop;

/// <summary>
/// The composer's folder chooser (plan revision 150): one of the app's small menus, opening upward from the folder line. A search box
/// at the top filters the folders by name and path as the user types, the most recently used first; Down goes into the list, Up and Down
/// move in it, Enter (in the box, the first folder listed) or a click picks one, and Escape closes it. Under the list, "Open a folder…"
/// and "New project…". The rows are the menus' own <see cref="MenuRow"/>: no pills, no cards.
/// </summary>
internal sealed class FolderChooser
{
    private const double Width = 360;
    private readonly Flyout _flyout = new() { Placement = FlyoutPlacementMode.TopEdgeAlignedLeft, ShouldConstrainToRootBounds = true, AreOpenCloseAnimationsEnabled = false };
    private readonly StackPanel _rows = new();
    private readonly StackPanel _frame = new() { Width = Width, Spacing = 4 };
    private readonly TextBox _search;
    private IReadOnlyList<WorkspaceChoice> _all = [];
    private IReadOnlyList<WorkspaceChoice> _shown = [];
    private string _current = string.Empty;

    public FolderChooser()
    {
        Border well = Views.Settings.SettingsControls.Search("Search folders", Filter, "composer.folder.search", out _search);
        well.Margin = new Thickness(4, 4, 4, 0);
        _frame.Children.Add(well);
        var scroller = new ScrollViewer { Content = _rows, MaxHeight = 296, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, IsTabStop = false };
        AutomationProperties.SetAutomationId(_rows, "composer.folder.list");
        AutomationProperties.SetName(_rows, "Folders");
        _frame.Children.Add(scroller);
        _frame.Children.Add(MenuRow.Rule());
        MenuRow open = MenuRow.Action("Open a folder…", "composer.folder.open");
        open.Run = () => Close(() => Command?.Invoke(FolderCommand.OpenFolder));
        MenuRow project = MenuRow.Action("New project…", "composer.folder.new");
        project.Run = () => Close(() => Command?.Invoke(FolderCommand.NewProject));
        _frame.Children.Add(open);
        _frame.Children.Add(project);
        _flyout.FlyoutPresenterStyle = (Style)Application.Current.Resources["Ag1MenuPresenter"];
        _flyout.Content = _frame;
        _flyout.Opened += (_, _) =>
        {
            Motion.MenuIn(_frame, 4);
            _ = _search.Focus(FocusState.Programmatic);
        };
        _search.KeyDown += OnSearchKey;
        _frame.KeyDown += OnRowKey;
    }

    /// <summary>A folder was picked, after the chooser closed.</summary>
    public Action<WorkspaceChoice>? Picked { get; set; }

    /// <summary>One of the commands under the list was chosen, after the chooser closed.</summary>
    public Action<FolderCommand>? Command { get; set; }

    /// <summary>Whether the chooser is open.</summary>
    public bool IsOpen => _flyout.IsOpen;

    /// <summary>Opens the chooser above <paramref name="anchor"/> with <paramref name="choices"/>, <paramref name="current"/> checked, the search box empty.</summary>
    public void Open(FrameworkElement anchor, IReadOnlyList<WorkspaceChoice> choices, string current)
    {
        _all = choices;
        _current = current;
        _search.Text = string.Empty;
        Filter(string.Empty);
        if (!_flyout.IsOpen)
        {
            _flyout.ShowAt(anchor, new FlyoutShowOptions { ShowMode = FlyoutShowMode.Standard, Placement = _flyout.Placement });
        }
    }

    private void Close(Action then)
    {
        _flyout.Hide();
        then();
    }

    private void Filter(string query)
    {
        _shown = WorkspaceChoices.Filter(_all, query);
        _rows.Children.Clear();
        foreach (WorkspaceChoice choice in _shown)
        {
            MenuRow row = MenuRow.Described(choice.Name, choice.RootPath, choice.Is(_current), choice.AutomationId, choice.AccessibleName);
            ToolTipService.SetToolTip(row, choice.RootPath);
            row.Run = () => Close(() => Picked?.Invoke(choice));
            _rows.Children.Add(row);
        }

        if (_shown.Count == 0)
        {
            _rows.Children.Add(MenuRow.Note(_all.Count == 0 ? "No folder yet. Open one, or start a new project." : "No folder matches. Open it with Open a folder, or start a new project.", "composer.folder.none"));
        }
    }

    /// <summary>In the search box: Enter picks the first folder listed, Down goes to it.</summary>
    private void OnSearchKey(object sender, KeyRoutedEventArgs args)
    {
        if (args.Key == Windows.System.VirtualKey.Enter && _shown.Count > 0)
        {
            args.Handled = true;
            WorkspaceChoice first = _shown[0];
            Close(() => Picked?.Invoke(first));
        }
        else if (args.Key == Windows.System.VirtualKey.Down && Rows() is { Count: > 0 } rows)
        {
            args.Handled = true;
            _ = rows[0].Focus(FocusState.Keyboard);
        }
    }

    /// <summary>On a row: Up and Down move through the folders and the commands, Up from the first returns to the search box.</summary>
    private void OnRowKey(object sender, KeyRoutedEventArgs args)
    {
        if (args.OriginalSource is not MenuRow row)
        {
            return;
        }

        List<MenuRow> rows = Rows();
        int at = rows.IndexOf(row);
        string key = args.Key.ToString();
        if (at == 0 && key is "Up")
        {
            args.Handled = true;
            _ = _search.Focus(FocusState.Keyboard);
        }
        else if (at >= 0 && (key is "Up" or "Down" or "Home" or "End") && KeySteps.MenuMove(at, rows.Count, key) is int next)
        {
            args.Handled = true;
            _ = rows[next].Focus(FocusState.Keyboard);
        }
    }

    /// <summary>The rows a key moves through: the folders listed, then the two commands.</summary>
    private List<MenuRow> Rows() => [.. _rows.Children.OfType<MenuRow>(), .. _frame.Children.OfType<MenuRow>()];
}
