using Ag1.Desktop.Presentation.Approvals;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Documents;
using Microsoft.UI.Xaml.Media;

namespace Ag1.Desktop.Approvals;

/// <summary>
/// How the approval sheet draws a request's values (v11, stage D; §7.10 rules 1 and 2). Every value is drawn whole, escaped as
/// <see cref="ApprovalText.Shown"/> gives it, wrapped inside the band, the dark field the sheet's hairlines and edges bound and
/// clip, so nothing in a value can draw outside it or look like the app's own words. The field the request is about is drawn large:
/// a command as one mono line after a prompt, a change as a proper diff block whose only colour is its counts; the rest as quiet rows
/// of a label and its value. Line breaks inside a value are drawn as the visible <c>↵</c>, muted, at the end of their line.
/// </summary>
internal static class ApprovalFields
{
    /// <summary>The width of a row's label.</summary>
    private const double LabelWidth = 120;

    /// <summary>
    /// The thing asked about, whole (the owner's card of 2026-12-13): the value wrapped in a quiet bordered block on the code surface,
    /// in mono unless it is a plan's prose, with a control at its top right that copies the value as given. Nothing in it is ever cut.
    /// </summary>
    public static Border Hero(ApprovalFieldItem field, string raw, bool prose)
    {
        var line = new Grid { ColumnSpacing = 8 };
        line.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        line.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        TextBlock value = Value(field, prose ? "Ag1TextUi" : "Ag1TextCode", "Ag1ForegroundBrush");
        value.VerticalAlignment = VerticalAlignment.Center;
        line.Children.Add(value);
        Button copy = CopyControl(raw, "approval.copy-value", "Copy the value of " + field.Label);
        copy.VerticalAlignment = VerticalAlignment.Top;
        copy.Margin = new Thickness(0, -2, -4, -2);
        Grid.SetColumn(copy, 1);
        line.Children.Add(copy);
        return Surface(line, new Thickness(12, 8, 8, 8));
    }

    /// <summary>The quiet bordered block on the code surface that holds the thing asked about.</summary>
    public static Border Surface(UIElement child, Thickness padding) => new()
    {
        Background = (Brush)Application.Current.Resources["Ag1CodeSurfaceBrush"],
        BorderBrush = (Brush)Application.Current.Resources["Ag1BorderBrush"],
        BorderThickness = new Thickness(1),
        CornerRadius = new CornerRadius(6),
        Padding = padding,
        Child = child,
    };

    /// <summary>A unified diff: its counts and the path field above, then each line with its mark, added lines on a lighter surface.</summary>
    public static FrameworkElement Diff(ApprovalFieldItem diff)
    {
        IReadOnlyList<DiffLine> lines = DiffLine.Parse(diff.Text);
        var block = new StackPanel();
        foreach (DiffLine line in lines)
        {
            block.Children.Add(Line(line));
        }

        AutomationProperties.SetAutomationId(block, diff.Id);
        AutomationProperties.SetName(block, diff.AccessibleName);
        return block;
    }

    /// <summary>The path a diff is of, with the diff's counts: the one place the sheet draws a colour.</summary>
    public static FrameworkElement DiffHeading(ApprovalFieldItem path, ApprovalFieldItem? diff)
    {
        var heading = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
        TextBlock name = Value(path, "Ag1TextCodeSmall", "Ag1ForegroundBrush");
        name.TextWrapping = TextWrapping.Wrap;
        heading.Children.Add(name);
        if (diff is not null)
        {
            (int added, int removed) = DiffLine.Count(DiffLine.Parse(diff.Text));
            TextBlock plus = Text("+" + added.ToString(System.Globalization.CultureInfo.CurrentCulture), "Ag1TextCodeSmall", "Ag1AddedBrush");
            TextBlock minus = Text("−" + removed.ToString(System.Globalization.CultureInfo.CurrentCulture), "Ag1TextCodeSmall", "Ag1RemovedBrush");
            AutomationProperties.SetName(plus, Lines(added) + " added");
            AutomationProperties.SetName(minus, Lines(removed) + " removed");
            heading.Children.Add(plus);
            heading.Children.Add(minus);
        }

        return heading;
    }

    /// <summary>A count of lines in words: "1 line", "3 lines".</summary>
    public static string Lines(int count) => count.ToString(System.Globalization.CultureInfo.CurrentCulture) + (count == 1 ? " line" : " lines");

    /// <summary>A quiet row: the Host's label, muted, and the value in small mono beside it, whole and wrapped.</summary>
    public static Grid Row(ApprovalFieldItem field, bool prose) =>
        Row(field.Label, Value(field, prose ? "Ag1TextCaption" : "Ag1TextCodeSmall", "Ag1SoftForegroundBrush"));

    /// <summary>A quiet row of Details: its label, muted, and its value, in the caption's type when it is the app's words.</summary>
    public static Grid Row(ApprovalCardLine line, bool prose)
    {
        TextBlock value = Value(new ApprovalFieldItem(-1, line.Label, line.Value), prose ? "Ag1TextCaption" : "Ag1TextCodeSmall", "Ag1SoftForegroundBrush");
        AutomationProperties.SetAutomationId(value, line.Id);
        AutomationProperties.SetName(value, line.AccessibleName);
        return Row(line.Label, value);
    }

    private static Grid Row(string label, TextBlock value)
    {
        var row = new Grid { ColumnSpacing = 12 };
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(LabelWidth) });
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        TextBlock name = Text(label, "Ag1TextCaption", "Ag1SubtleForegroundBrush");
        name.TextWrapping = TextWrapping.Wrap;
        AutomationProperties.SetAccessibilityView(name, Microsoft.UI.Xaml.Automation.Peers.AccessibilityView.Raw);
        row.Children.Add(name);
        Grid.SetColumn(value, 1);
        row.Children.Add(value);
        return row;
    }

    /// <summary>A control that puts <paramref name="text"/> on the clipboard.</summary>
    public static Button CopyControl(string text, string id, string name)
    {
        var copy = new Button
        {
            Style = (Style)Application.Current.Resources["Ag1IconButton"],
            Width = 24,
            Height = 24,
            Content = new FontIcon { Glyph = "", FontSize = 12 },
        };
        ToolTipService.SetToolTip(copy, name);
        AutomationProperties.SetAutomationId(copy, id);
        AutomationProperties.SetName(copy, name);
        copy.Click += (_, _) => Faults.Copy(text);
        return copy;
    }

    /// <summary>A text of the sheet in one of the type styles and brushes.</summary>
    public static TextBlock Text(string text, string style, string brush)
    {
        var block = new TextBlock
        {
            Text = text,
            Style = (Style)Application.Current.Resources[style],
            Foreground = (Brush)Application.Current.Resources[brush],
            TextWrapping = TextWrapping.NoWrap,
            IsTextSelectionEnabled = false,
        };
        if (style.StartsWith("Ag1TextCode", StringComparison.Ordinal))
        {
            // What is approved is read as written: no ligatures (the polish list of 2026-12-03).
            Views.Transcript.Ui.Literal(block);
        }

        return block;
    }

    /// <summary>A field's value, escaped, whole and wrapped, its line breaks drawn as a muted <c>↵</c>, named for UI Automation.</summary>
    public static TextBlock Value(ApprovalFieldItem field, string style, string brush)
    {
        TextBlock value = Text(string.Empty, style, brush);
        value.TextWrapping = TextWrapping.Wrap;
        value.IsTextSelectionEnabled = true;
        string[] lines = field.Text.Split('\n');
        for (int at = 0; at < lines.Length; at++)
        {
            string line = lines[at];
            bool broken = line.EndsWith(ApprovalText.LineBreak, StringComparison.Ordinal);
            value.Inlines.Add(new Run { Text = broken ? line[..^1] : line });
            if (broken)
            {
                value.Inlines.Add(new Run { Text = ApprovalText.LineBreak, Foreground = (Brush)Application.Current.Resources["Ag1SubtleForegroundBrush"] });
            }

            if (at < lines.Length - 1)
            {
                value.Inlines.Add(new LineBreak());
            }
        }

        AutomationProperties.SetAutomationId(value, field.Id);
        AutomationProperties.SetName(value, field.AccessibleName);
        return value;
    }

    private static Grid Line(DiffLine line)
    {
        var row = new Grid { Padding = new Thickness(12, 0, 16, 0) };
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(24) });
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        if (line.Kind == DiffLineKind.Added)
        {
            row.Background = (Brush)Application.Current.Resources["Ag1CardBrush"];
        }

        string brush = line.Kind switch
        {
            DiffLineKind.Added => "Ag1ForegroundBrush",
            DiffLineKind.Context => "Ag1MutedForegroundBrush",
            _ => "Ag1SubtleForegroundBrush",
        };
        TextBlock mark = Text(line.Mark, "Ag1TextCodeSmall", "Ag1SubtleForegroundBrush");
        mark.HorizontalAlignment = HorizontalAlignment.Center;
        mark.LineHeight = 20;
        row.Children.Add(mark);
        TextBlock text = Text(line.Text, "Ag1TextCodeSmall", brush);
        text.LineHeight = 20;
        text.TextWrapping = TextWrapping.Wrap;
        if (line.Kind == DiffLineKind.Removed)
        {
            text.TextDecorations = Windows.UI.Text.TextDecorations.Strikethrough;
        }

        if (line.Broken)
        {
            text.Inlines.Add(new Run { Text = ApprovalText.LineBreak, Foreground = (Brush)Application.Current.Resources["Ag1SubtleForegroundBrush"], TextDecorations = Windows.UI.Text.TextDecorations.None });
        }

        Grid.SetColumn(text, 1);
        row.Children.Add(text);
        AutomationProperties.SetAccessibilityView(row, Microsoft.UI.Xaml.Automation.Peers.AccessibilityView.Raw);
        return row;
    }
}
