using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Documents;
using Microsoft.UI.Xaml.Media;

namespace Ag1.Desktop.Views.Settings;

/// <summary>
/// The pieces Settings' views build in code, on the theme's styles (the v13 boards, Cursor's layout): the page's muted line, a group's
/// small label, a group's soft panel of rows parted by hairlines, a row (a name, an optional muted line, its control at the right), a
/// key-value row, key caps, a muted line whose parts are parted by quiet separators, and the outline mark of a problem. The controls
/// themselves are <see cref="SettingsControls"/>'. A row carries its name as a mark, so "Search settings" can bring it into view.
/// Nothing here holds data.
/// </summary>
internal static class SettingsParts
{
    /// <summary>The prefix of the mark a row with a name carries in its <see cref="FrameworkElement.Tag"/>.</summary>
    public const string SettingMark = "setting:";

    /// <summary>The page's muted line under its title.</summary>
    public static TextBlock Lead(string words) => new() { Text = words, Style = Style("Ag1SettingsLead"), TextWrapping = TextWrapping.Wrap };

    /// <summary>A group's small muted label, 24 px under what is above it; <paramref name="first"/> is kept for the older callers.</summary>
    public static Border Heading(string words, bool first = false)
    {
        _ = first;
        var heading = new TextBlock { Text = words, Style = Style("Ag1SettingsHeading") };
        AutomationProperties.SetHeadingLevel(heading, Microsoft.UI.Xaml.Automation.Peers.AutomationHeadingLevel.Level2);
        return new Border { Style = Style("Ag1SettingsSection"), Child = heading };
    }

    /// <summary>A group's soft panel of <paramref name="rows"/>, a hairline between each two.</summary>
    public static Border Frame(IEnumerable<UIElement> rows)
    {
        ArgumentNullException.ThrowIfNull(rows);
        var stack = new StackPanel();
        foreach (UIElement row in rows)
        {
            if (stack.Children.Count > 0)
            {
                stack.Children.Add(new Border { Style = Style("Ag1SettingsRule") });
            }

            stack.Children.Add(row);
        }

        return new Border { Style = Style("Ag1SettingsList"), Child = stack };
    }

    /// <summary>A group: its label (none when empty) and its panel of <paramref name="rows"/>.</summary>
    public static StackPanel Group(string label, params UIElement[] rows)
    {
        var group = new StackPanel();
        group.Children.Add(label.Length > 0 ? Heading(label) : new Border { Height = 24 });
        group.Children.Add(Frame(rows));
        return group;
    }

    /// <summary>A panel holding one element that is not a list of rows, such as a list of choices or a form, 16 px inside.</summary>
    public static Border Block(UIElement child, bool inset = true) => new() { Style = Style("Ag1SettingsList"), Child = child, Padding = inset ? new Thickness(16, 12, 16, 16) : new Thickness(0) };

    /// <summary>
    /// A row of a panel (the boards): <paramref name="name"/> in the medium weight, <paramref name="line"/> muted under it when given, and
    /// <paramref name="control"/> at the right; 12 by 16 px inside, 16 px between the words and the control.
    /// </summary>
    public static Grid Setting(string name, string? line, FrameworkElement? control)
    {
        TextBlock? muted = line is { Length: > 0 } ? new TextBlock { Text = line } : null;
        return Setting(name, muted, control);
    }

    /// <summary>A row of a panel whose muted line is given as a text block, so that its view can change the words in place.</summary>
    public static Grid Setting(string name, TextBlock? line, FrameworkElement? control)
    {
        double pad = Theming.LiveAppearance.Sizes.RowPadding;
        var row = new Grid { ColumnSpacing = 16, Padding = new Thickness(16, pad, 16, pad), MinHeight = 20 + (2 * pad), Tag = SettingMark + name };
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        var words = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
        words.Children.Add(new TextBlock { Text = name, Style = Style("Ag1SettingsName"), TextWrapping = TextWrapping.Wrap });
        if (line is not null)
        {
            line.Style = Style("Ag1SettingsLine");
            line.TextWrapping = TextWrapping.Wrap;
            words.Children.Add(line);
        }

        row.Children.Add(words);
        if (control is not null)
        {
            control.VerticalAlignment = VerticalAlignment.Center;
            EndOnEdge(control);
            Grid.SetColumn(control, 1);
            row.Children.Add(control);
        }

        return row;
    }

    /// <summary>A row of a panel: words at the left in the foreground, <paramref name="end"/> at the right.</summary>
    public static Grid Row(string words, UIElement? end, string? name = null)
    {
        double pad = Theming.LiveAppearance.Sizes.RowPadding;
        var row = new Grid { MinHeight = 20 + (2 * pad), Padding = new Thickness(16, pad, 16, pad), ColumnSpacing = 16, Tag = SettingMark + words };
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        row.Children.Add(new TextBlock { Text = words, Style = Style("Ag1TextInterface"), VerticalAlignment = VerticalAlignment.Center, TextWrapping = TextWrapping.Wrap });
        if (end is FrameworkElement placed)
        {
            EndOnEdge(placed);
            Grid.SetColumn(placed, 1);
            placed.VerticalAlignment = VerticalAlignment.Center;
            row.Children.Add(placed);
        }

        if (name is not null)
        {
            AutomationProperties.SetName(row, name);
        }

        return row;
    }

    /// <summary>A key-value row of a panel: the key in the secondary colour in a 160 px column, the value, ids in mono, selectable.</summary>
    public static Grid Fact(string key, string value, string automationId, bool code = false)
    {
        var row = new Grid { MinHeight = 40, ColumnSpacing = 16, Padding = new Thickness(16, 8, 16, 8), Tag = SettingMark + key };
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(160) });
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        row.Children.Add(new TextBlock { Text = key, Style = Style("Ag1TextInterface"), Foreground = Brush("Ag1MutedForegroundBrush"), VerticalAlignment = VerticalAlignment.Center });
        var shown = new TextBlock
        {
            Text = value,
            Style = Style(code ? "Ag1TextCodeSmall" : "Ag1TextInterface"),
            TextWrapping = TextWrapping.Wrap,
            IsTextSelectionEnabled = true,
            VerticalAlignment = VerticalAlignment.Center,
        };
        AutomationProperties.SetAutomationId(shown, automationId);
        AutomationProperties.SetName(shown, key + ": " + value);
        Grid.SetColumn(shown, 1);
        row.Children.Add(shown);
        return row;
    }

    /// <summary>A quiet line of help or a note at the foot of a group, 8 px under its panel and 8 px in.</summary>
    public static TextBlock Foot(string words) => new() { Text = words, Style = Style("Ag1SettingsHelp"), Margin = new Thickness(8, 8, 8, 0), TextWrapping = TextWrapping.Wrap };

    /// <summary>Key caps: each key of <paramref name="keys"/> in its own small raised cap.</summary>
    public static StackPanel Keys(string keys)
    {
        var caps = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 4 };
        foreach (string key in keys.Split(' ', StringSplitOptions.RemoveEmptyEntries))
        {
            caps.Children.Add(new Border { Style = Style("Ag1KeyCap"), Child = new TextBlock { Text = key, Style = Style("Ag1TextHelp"), Foreground = Brush("Ag1MutedForegroundBrush"), VerticalAlignment = VerticalAlignment.Center } });
        }

        AutomationProperties.SetAccessibilityView(caps, Microsoft.UI.Xaml.Automation.Peers.AccessibilityView.Raw);
        return caps;
    }

    /// <summary>Fills <paramref name="line"/> with <paramref name="parts"/>, parted by "·" in a quieter grey.</summary>
    public static void Dotted(TextBlock line, IEnumerable<string> parts)
    {
        ArgumentNullException.ThrowIfNull(line);
        ArgumentNullException.ThrowIfNull(parts);
        line.Inlines.Clear();
        foreach (string part in parts.Where(static part => part.Length > 0))
        {
            if (line.Inlines.Count > 0)
            {
                line.Inlines.Add(new Run { Text = " · ", Foreground = Brush("Ag1FieldBorderHoverBrush") });
            }

            line.Inlines.Add(new Run { Text = part });
        }
    }

    /// <summary>The outline data of the problem mark: a circle with an exclamation inside, drawn like Settings' other 16 px icons.</summary>
    public const string ProblemMarkData = "M13.5,8 A5.5,5.5 0 1 1 2.5,8 A5.5,5.5 0 1 1 13.5,8 M8,4.9 V8.7 M8,10.7 V11.2";

    /// <summary>The 16 px outline mark before a problem's words, stroked in the foreground; never coloured.</summary>
    public static Microsoft.UI.Xaml.Shapes.Path ProblemMark()
    {
        Microsoft.UI.Xaml.Shapes.Path mark = SettingsNav.Icon(ProblemMarkData, 16);
        mark.Stroke = Brush("Ag1ForegroundBrush");
        return mark;
    }

    /// <summary>
    /// Gives every segment of a segmented choice the width of the widest, so the segments are spaced evenly whatever their words; measured
    /// once the choice is in the page, in the chosen segment's medium weight.
    /// </summary>
    public static void Even(FrameworkElement choices)
    {
        ArgumentNullException.ThrowIfNull(choices);
        choices.Loaded += (_, _) =>
        {
            List<RadioButton> segments = choices switch
            {
                RadioButtons buttons => [.. buttons.Items.OfType<RadioButton>()],
                Panel panel => [.. panel.Children.OfType<RadioButton>()],
                _ => [],
            };
            double widest = 0;
            foreach (RadioButton segment in segments)
            {
                segment.ClearValue(FrameworkElement.WidthProperty);
                segment.Measure(new Windows.Foundation.Size(double.PositiveInfinity, double.PositiveInfinity));
                widest = Math.Max(widest, segment.DesiredSize.Width);
            }

            // The chosen segment's words are medium, a little wider than regular: a few pixels more keep any segment from clipping.
            foreach (RadioButton segment in segments)
            {
                segment.Width = Math.Ceiling(widest) + 4;
            }
        };
    }

    /// <summary>The width of a choice at a row's end (Tokens.xaml), so that the choices of a panel share their left edge.</summary>
    public static double ChoiceWidth => (double)Application.Current.Resources["Ag1SettingsChoiceWidth"];

    /// <summary>The width of a field that takes a key or an address (Tokens.xaml); it narrows with a narrow column.</summary>
    public static double FieldWidth => (double)Application.Current.Resources["Ag1SettingsFieldWidth"];

    /// <summary>A quiet button's inset (Tokens.xaml): a quiet button at a row's edge is drawn out by it, so its words meet the edge.</summary>
    public static double QuietInset => ((Thickness)Application.Current.Resources["Ag1SettingsQuietPadding"]).Left;

    /// <summary>Draws a quiet button at a row's end out by its inset, so its words end on the line the other rows' controls end on.</summary>
    private static void EndOnEdge(FrameworkElement control)
    {
        if (control is Button { Style: { } style } && ReferenceEquals(style, Style("Ag1SettingsQuiet")))
        {
            control.Margin = new Thickness(control.Margin.Left, control.Margin.Top, -QuietInset, control.Margin.Bottom);
        }
    }

    /// <summary>A style of the theme.</summary>
    public static Style Style(string key) => (Style)Application.Current.Resources[key];

    /// <summary>A brush of the theme.</summary>
    public static Brush Brush(string key) => (Brush)Application.Current.Resources[key];
}
