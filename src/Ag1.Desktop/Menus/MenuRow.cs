using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Automation.Peers;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Shapes;

namespace Ag1.Desktop.Menus;

/// <summary>
/// One row of the app's small menus (v11, stage D): its words at the left, and at the right a quiet word, a number key, a check or a
/// chevron. It is a button, so Enter, Space, a click and UI Automation's Invoke all choose it, and it tells UI Automation it is a menu
/// item. A row that opens another page of its menu says so, and the Right key opens it.
/// </summary>
internal sealed class MenuRow : Button
{
    private static readonly double[] Check = [3, 7.3, 5.8, 10, 11, 4.5];
    private static readonly double[] Chevron = [4.5, 3, 7.5, 6, 4.5, 9];
    private static readonly double[] BackChevron = [7.5, 3, 4.5, 6, 7.5, 9];

    private MenuRow(string id, string name, bool opensPage)
    {
        Style = Resource<Style>("Ag1MenuRow");
        OpensPage = opensPage;
        Click += (_, _) => Run?.Invoke();
        AutomationProperties.SetAutomationId(this, id);
        AutomationProperties.SetName(this, name);
    }

    /// <summary>Whether choosing it opens another page of its menu.</summary>
    public bool OpensPage { get; }

    /// <summary>What choosing it does: a click, Enter, Space, Invoke, and Right on a row that opens a page.</summary>
    public Action? Run { get; set; }

    /// <summary>
    /// A choice: <paramref name="label"/> (and a muted <paramref name="after"/> word after it), with a check at the right when
    /// <paramref name="chosen"/>, else <paramref name="key"/>, the number that chooses it, muted.
    /// </summary>
    public static MenuRow Choice(string label, string after, bool chosen, string key, string id, string name)
    {
        var row = new MenuRow(id, name + (chosen ? ", chosen" : string.Empty), opensPage: false);
        Grid line = Line(Words(label, after));
        line.Children.Add(chosen ? Glyph(Check, 14, "Ag1ForegroundBrush", 1.5) : Muted(key));
        row.Content = line;
        return row;
    }

    /// <summary>A row that opens another page of the menu: its words, a muted value, and a chevron.</summary>
    public static MenuRow Opener(string label, string value, string id, string name)
    {
        var row = new MenuRow(id, name, opensPage: true);
        Grid line = Line(Words(label, string.Empty));
        var end = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, VerticalAlignment = VerticalAlignment.Center };
        if (value.Length > 0)
        {
            end.Children.Add(Muted(value));
        }

        end.Children.Add(Glyph(Chevron, 12, "Ag1SubtleForegroundBrush", 1.3));
        Grid.SetColumn(end, 1);
        line.Children.Add(end);
        row.Content = line;
        return row;
    }

    /// <summary>A row of two lines: a choice's name and one muted line of what it does, checked at the right when it holds.</summary>
    public static MenuRow Described(string label, string description, bool chosen, string id, string name)
    {
        var row = new MenuRow(id, name + (chosen ? ", chosen" : string.Empty), opensPage: false) { Style = Resource<Style>("Ag1MenuRowTall") };
        var words = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
        words.Children.Add(Text(label, "Ag1TextUi", "Ag1ForegroundBrush"));
        TextBlock line = Text(description, "Ag1TextCaption", "Ag1SubtleForegroundBrush");

        // The line wraps rather than losing its end: a level's one line is what it means (the access levels of 2026-12-03).
        line.TextWrapping = TextWrapping.Wrap;
        line.TextTrimming = TextTrimming.None;
        line.VerticalAlignment = VerticalAlignment.Top;
        words.Children.Add(line);
        words.Margin = new Thickness(0, 8, 0, 8);
        row.Height = double.NaN;
        row.MinHeight = 48;
        Grid grid = Line(words);
        if (chosen)
        {
            grid.Children.Add(Glyph(Check, 14, "Ag1ForegroundBrush", 1.5));
        }

        row.Content = grid;
        return row;
    }

    /// <summary>The first row of a page opened from the menu: a chevron back and the page's name; Left and Escape do the same.</summary>
    public static MenuRow Back(string label, string id)
    {
        var row = new MenuRow(id, "Back to the menu from " + label, opensPage: false);
        var line = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
        Polyline back = Glyph(BackChevron, 12, "Ag1SubtleForegroundBrush", 1.3);
        Grid.SetColumn(back, 0);
        line.Children.Add(back);
        line.Children.Add(Text(label, "Ag1TextUiMedium", "Ag1ForegroundBrush"));
        row.Content = line;
        return row;
    }

    /// <summary>A plain action, its words only.</summary>
    public static MenuRow Action(string label, string id)
    {
        var row = new MenuRow(id, label.TrimEnd('…'), opensPage: false);
        row.Content = Line(Text(label, "Ag1TextUi", "Ag1SoftForegroundBrush"));
        return row;
    }

    /// <summary>A line of the menu that cannot be chosen: a note, a problem, or why the choices are off.</summary>
    public static TextBlock Note(string text, string id)
    {
        TextBlock note = Text(text, "Ag1TextCaption", "Ag1MutedForegroundBrush");
        note.TextWrapping = TextWrapping.Wrap;
        note.Margin = new Thickness(12, 4, 12, 8);
        AutomationProperties.SetAutomationId(note, id);
        AutomationProperties.SetName(note, text);
        return note;
    }

    /// <summary>The hairline between a menu's groups.</summary>
    public static Border Rule() => new()
    {
        Height = 1,
        Margin = new Thickness(4),
        Background = Resource<Brush>("Ag1BorderBrush"),
        IsHitTestVisible = false,
    };

    /// <summary>A small upper-case heading over a group, as "More models" groups by provider.</summary>
    public static TextBlock Heading(string text)
    {
        TextBlock heading = Text(text.ToUpperInvariant(), "Ag1TextLabel", "Ag1SubtleForegroundBrush");
        heading.Margin = new Thickness(12, 8, 12, 4);
        AutomationProperties.SetName(heading, text);
        AutomationProperties.SetHeadingLevel(heading, AutomationHeadingLevel.Level2);
        return heading;
    }

    /// <summary>A text of the menu in one of the type styles and brushes.</summary>
    public static TextBlock Text(string text, string style, string brush) => new()
    {
        Text = text,
        Style = Resource<Style>(style),
        Foreground = Resource<Brush>(brush),
        TextWrapping = TextWrapping.NoWrap,
        VerticalAlignment = VerticalAlignment.Center,
    };

    /// <summary>A stroked glyph of the menu, a line through <paramref name="points"/> (x, y pairs) on a 12 or 14 px square.</summary>
    public static Polyline Glyph(double[] points, double size, string brush, double stroke)
    {
        ArgumentNullException.ThrowIfNull(points);
        var glyph = new Polyline
        {
            Width = size,
            Height = size,
            Stroke = Resource<Brush>(brush),
            StrokeThickness = stroke,
            StrokeLineJoin = PenLineJoin.Round,
            VerticalAlignment = VerticalAlignment.Center,
        };
        for (int at = 0; at + 1 < points.Length; at += 2)
        {
            glyph.Points.Add(new Windows.Foundation.Point(points[at], points[at + 1]));
        }

        Grid.SetColumn(glyph, 1);
        return glyph;
    }

    protected override AutomationPeer OnCreateAutomationPeer() => new MenuRowPeer(this);

    private static Grid Line(UIElement words)
    {
        var line = new Grid { ColumnSpacing = 12 };
        line.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        line.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        line.Children.Add(words);
        return line;
    }

    private static StackPanel Words(string label, string after)
    {
        var words = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 4, VerticalAlignment = VerticalAlignment.Center };
        TextBlock name = Text(label, "Ag1TextUi", "Ag1ForegroundBrush");
        name.TextTrimming = TextTrimming.CharacterEllipsis;
        words.Children.Add(name);
        if (after.Length > 0)
        {
            words.Children.Add(Text(after, "Ag1TextUi", "Ag1SubtleForegroundBrush"));
        }

        return words;
    }

    private static TextBlock Muted(string text)
    {
        TextBlock muted = Text(text, "Ag1TextCaption", "Ag1SubtleForegroundBrush");
        Grid.SetColumn(muted, 1);
        return muted;
    }

    private static T Resource<T>(string key) => (T)Application.Current.Resources[key];
}
