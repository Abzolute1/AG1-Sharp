using System.Collections.Specialized;
using System.ComponentModel;
using Ag1.Desktop.Menus;
using Ag1.Desktop.Presentation.Preview;
using Ag1.Desktop.Views.Transcript;
using Microsoft.UI.Input;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Windows.Foundation;

namespace Ag1.Desktop.Views.Preview;

/// <summary>
/// The strip of tabs in the preview's header (2026-12-13), drawn from <see cref="PreviewTabs"/>: one small quiet tab for each page of the
/// chat and its board of mockups, the shown one on the control fill with a small x; a title is drawn as plain text, trimmed with an
/// ellipsis, its path in the tooltip. It never wraps and never pushes the header's buttons out: what does not fit waits behind one "more"
/// button, whose list opens below it (<see cref="PreviewTabFit"/>). Left and Right move between the tabs, Home and End go to the ends, Delete
/// closes the focused tab, and a middle click closes the one under the pointer.
/// </summary>
internal sealed class PreviewTabStrip : Grid
{
    /// <summary>The widest a title is drawn, in pixels, before its ellipsis.</summary>
    private const double WidestTitle = 168;

    /// <summary>The narrowest a title is drawn when the strip is short of room.</summary>
    private const double NarrowestTitle = 48;

    /// <summary>The width the "more" button takes, its margin with it.</summary>
    private const double MoreWidth = 32;

    private static readonly double[] Down = [3, 4.5, 6, 7.5, 9, 4.5];

    private readonly StackPanel _row = new() { Orientation = Orientation.Horizontal, Spacing = 2, VerticalAlignment = VerticalAlignment.Center };
    private readonly Button _more;
    private readonly MenuSheet _menu;
    private readonly List<(PreviewTab Tab, Grid Cell, Button Button, TextBlock Title)> _cells = [];
    private PreviewTabs? _tabs;
    private IReadOnlyList<int> _listed = [];
    private bool _fitting;

    public PreviewTabStrip()
    {
        ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        VerticalAlignment = VerticalAlignment.Center;
        AutomationProperties.SetAutomationId(this, "preview.tabs");
        AutomationProperties.SetName(this, "Pages of this chat");
        Children.Add(_row);
        _more = new Button
        {
            Style = Ui.Style("Ag1IconButton"),
            Margin = new Thickness(4, 0, 0, 0),
            Visibility = Visibility.Collapsed,
            Content = MenuRow.Glyph(Down, 12, "Ag1MutedForegroundBrush", 1.3),
        };
        SetColumn(_more, 1);
        AutomationProperties.SetAutomationId(_more, "preview.tabs.more");
        Children.Add(_more);
        _menu = new MenuSheet(_more, _more, FlyoutPlacementMode.BottomEdgeAlignedRight, 260, List);
        SizeChanged += (_, _) => Fit();
        KeyDown += OnKey;
    }

    /// <summary>The owner chose a tab: its page is shown.</summary>
    public Action<PreviewTab>? Chosen { get; set; }

    /// <summary>The owner closed a tab.</summary>
    public Action<PreviewTab>? Closing { get; set; }

    /// <summary>Draws <paramref name="tabs"/>, and follows them.</summary>
    public void Attach(PreviewTabs tabs)
    {
        ArgumentNullException.ThrowIfNull(tabs);
        _tabs = tabs;
        tabs.Items.CollectionChanged += OnItems;
        Sync();
    }

    private void OnItems(object? sender, NotifyCollectionChangedEventArgs args) => Sync();

    private void OnTab(object? sender, PropertyChangedEventArgs args) => Later();

    /// <summary>Makes the tabs again from the strip's items, the keyboard staying on the tab it was on.</summary>
    private void Sync()
    {
        string? focused = _cells.FirstOrDefault(static cell => cell.Button.FocusState != FocusState.Unfocused).Tab?.Key;
        foreach ((PreviewTab tab, _, _, _) in _cells)
        {
            tab.PropertyChanged -= OnTab;
        }

        _cells.Clear();
        _row.Children.Clear();
        foreach (PreviewTab tab in _tabs?.Items ?? [])
        {
            tab.PropertyChanged += OnTab;
            (Grid cell, Button button, TextBlock title) = Cell(tab);
            _cells.Add((tab, cell, button, title));
            _row.Children.Add(cell);
        }

        Fit();
        if (_cells.FirstOrDefault(cell => string.Equals(cell.Tab.Key, focused, StringComparison.Ordinal)) is { Button: { } again })
        {
            _ = again.Focus(FocusState.Keyboard);
        }

        _menu.Rebuild();
    }

    /// <summary>A change of a tab's title, count or mark, drawn once the change is whole.</summary>
    private void Later() => DispatcherQueue?.TryEnqueue(Sync);

    /// <summary>One tab: the button with its title and count, and for the shown tab, its small x over the button's end.</summary>
    private (Grid Cell, Button Button, TextBlock Title) Cell(PreviewTab tab)
    {
        bool current = tab.IsCurrent;
        TextBlock title = Ui.Text("Ag1TextUi", tab.Title, current ? "Ag1ForegroundBrush" : "Ag1MutedForegroundBrush");
        title.TextTrimming = TextTrimming.CharacterEllipsis;
        title.TextWrapping = TextWrapping.NoWrap;
        title.MaxWidth = WidestTitle;
        title.VerticalAlignment = VerticalAlignment.Center;
        var words = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6, VerticalAlignment = VerticalAlignment.Center };
        words.Children.Add(title);
        if (tab.CountText.Length > 0)
        {
            TextBlock count = Ui.Text("Ag1TextCaption", tab.CountText, "Ag1SubtleForegroundBrush");
            count.VerticalAlignment = VerticalAlignment.Center;
            words.Children.Add(count);
        }

        var button = new Button
        {
            Style = Ui.Style("Ag1ChipButton"),
            Content = words,
            Padding = new Thickness(10, 0, current ? 28 : 10, 0),
            Background = Ui.Brush(current ? "Ag1ControlBrush" : "Ag1TransparentBrush"),
        };
        ToolTipService.SetToolTip(button, tab.Path);
        AutomationProperties.SetAutomationId(button, tab.AutomationId);
        AutomationProperties.SetName(button, tab.AccessibleName);
        AutomationProperties.SetItemStatus(button, current ? "Shown" : string.Empty);
        button.Click += (_, _) => Chosen?.Invoke(tab);
        var cell = new Grid { VerticalAlignment = VerticalAlignment.Center };
        cell.Children.Add(button);
        cell.PointerReleased += (_, args) =>
        {
            if (args.GetCurrentPoint(cell).Properties.PointerUpdateKind == PointerUpdateKind.MiddleButtonReleased)
            {
                Closing?.Invoke(tab);
                args.Handled = true;
            }
        };
        if (current)
        {
            var close = new Button
            {
                Style = Ui.Style("Ag1SmallIconButton"),
                Width = 20,
                Height = 20,
                Margin = new Thickness(0, 0, 4, 0),
                HorizontalAlignment = HorizontalAlignment.Right,
                IsTabStop = false,
                Content = new Microsoft.UI.Xaml.Shapes.Path
                {
                    Width = 10,
                    Height = 10,
                    Stroke = Ui.Brush("Ag1MutedForegroundBrush"),
                    StrokeThickness = 1.2,
                    StrokeStartLineCap = PenLineCap.Round,
                    StrokeEndLineCap = PenLineCap.Round,
                    Data = (Geometry)Microsoft.UI.Xaml.Markup.XamlBindingHelper.ConvertValue(typeof(Geometry), "M1.5,1.5 L8.5,8.5 M8.5,1.5 L1.5,8.5"),
                },
            };
            ToolTipService.SetToolTip(close, "Close this tab");
            AutomationProperties.SetAutomationId(close, tab.AutomationId + ".close");
            AutomationProperties.SetName(close, "Close the tab " + tab.Title);
            close.Click += (_, _) => Closing?.Invoke(tab);
            cell.Children.Add(close);
        }

        return (cell, button, title);
    }

    /// <summary>
    /// Draws the tabs that fit and puts the rest behind "more": the shown tab always drawn, titles narrowed first when even one tab is
    /// wider than the room.
    /// </summary>
    private void Fit()
    {
        if (_fitting || _cells.Count == 0 || ActualWidth <= 0)
        {
            _more.Visibility = Visibility.Collapsed;
            return;
        }

        _fitting = true;
        try
        {
            double room = ActualWidth;
            double widest = Math.Clamp(room - MoreWidth - 48, NarrowestTitle, WidestTitle);
            var widths = new List<double>(_cells.Count);
            foreach ((_, Grid cell, _, TextBlock title) in _cells)
            {
                title.MaxWidth = widest;
                cell.Visibility = Visibility.Visible;
                cell.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
                widths.Add(cell.DesiredSize.Width + _row.Spacing);
            }

            int current = _cells.FindIndex(static cell => cell.Tab.IsCurrent);
            (IReadOnlyList<int> drawn, IReadOnlyList<int> listed) = PreviewTabFit.Split(widths, room, MoreWidth, current);
            for (int index = 0; index < _cells.Count; index++)
            {
                _cells[index].Cell.Visibility = drawn.Contains(index) ? Visibility.Visible : Visibility.Collapsed;
            }

            _listed = listed;
            _more.Visibility = listed.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
            string more = listed.Count == 1 ? "1 more tab" : listed.Count + " more tabs";
            ToolTipService.SetToolTip(_more, more);
            AutomationProperties.SetName(_more, more);
        }
        finally
        {
            _fitting = false;
        }
    }

    /// <summary>The "more" list: the tabs that did not fit, the shown one checked; a row shows its page.</summary>
    private StackPanel List()
    {
        var page = new StackPanel();
        foreach (int index in _listed.Where(index => index < _cells.Count))
        {
            PreviewTab tab = _cells[index].Tab;
            MenuRow row = MenuRow.Choice(tab.Title, tab.CountText, tab.IsCurrent, string.Empty, "preview.tabs.more." + (tab.IsMockups ? "mockups" : tab.Key), tab.AccessibleName);
            ToolTipService.SetToolTip(row, tab.Path);
            row.Run = () => _menu.Close(() => Chosen?.Invoke(tab));
            page.Children.Add(row);
        }

        return page;
    }

    /// <summary>Left and Right move between the drawn tabs and "more", Home and End to the ends; Delete closes the focused tab.</summary>
    private void OnKey(object sender, KeyRoutedEventArgs args)
    {
        List<Control> stops = [.. _cells.Where(static cell => cell.Cell.Visibility == Visibility.Visible).Select(static cell => (Control)cell.Button)];
        if (_more.Visibility == Visibility.Visible)
        {
            stops.Add(_more);
        }

        int at = stops.FindIndex(stop => ReferenceEquals(stop, args.OriginalSource));
        if (at < 0)
        {
            return;
        }

        int? next = args.Key switch
        {
            Windows.System.VirtualKey.Left => Math.Max(0, at - 1),
            Windows.System.VirtualKey.Right => Math.Min(stops.Count - 1, at + 1),
            Windows.System.VirtualKey.Home => 0,
            Windows.System.VirtualKey.End => stops.Count - 1,
            _ => null,
        };
        if (next is { } to)
        {
            _ = stops[to].Focus(FocusState.Keyboard);
            args.Handled = true;
        }
        else if (args.Key == Windows.System.VirtualKey.Delete && _cells.FirstOrDefault(cell => ReferenceEquals(cell.Button, args.OriginalSource)) is { Tab: { } tab })
        {
            Closing?.Invoke(tab);
            args.Handled = true;
        }
    }
}
