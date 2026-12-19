using Ag1.Desktop.Presentation.Conversation;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Automation.Peers;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;

namespace Ag1.Desktop.Views.Transcript;

/// <summary>
/// A diff's line as the work list and the Changes review draw it (the polish pass of 2026-12-03): the sign in a narrow column in the
/// quiet green or red of the change counts, the line under a faint wash of the same colour, its text in the code font on one line that
/// never wraps (a long line scrolls sideways with its box). Unchanged lines have no sign and no wash, in the muted grey; a gap is a
/// quiet ellipsis with how many lines it hides; a note is a line of words. The counts' two colours are the transcript's only colour.
/// </summary>
internal static class DiffLines
{
    /// <summary>How strong the wash of an added or removed line is: about 8 % of the counts' colour.</summary>
    private const byte Wash = 0x16;

    public static Grid Line(DiffLine line)
    {
        ArgumentNullException.ThrowIfNull(line);
        var row = new Grid { Padding = new Thickness(0, 0, 12, 0) };
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(24) });
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        string? hue = line.Kind switch
        {
            DiffLineKind.Added => "Ag1AddedBrush",
            DiffLineKind.Removed => "Ag1RemovedBrush",
            _ => null,
        };
        string sign = line.Kind switch
        {
            DiffLineKind.Gap => "⋯",
            DiffLineKind.Added or DiffLineKind.Removed => line.Sign,
            _ => string.Empty,
        };
        TextBlock mark = ReadingType.Small(Ui.Text("Ag1TextCodeSmall", sign, hue ?? "Ag1SubtleForegroundBrush"), codeLine: true);
        mark.IsTextSelectionEnabled = false;
        mark.HorizontalAlignment = HorizontalAlignment.Center;
        string ink = line.Kind switch
        {
            DiffLineKind.Added => "Ag1SoftForegroundBrush",
            DiffLineKind.Removed => "Ag1MutedForegroundBrush",
            _ => "Ag1SubtleForegroundBrush",
        };
        TextBlock text = Ui.Text(line.Kind is DiffLineKind.Gap or DiffLineKind.Note ? "Ag1TextMeta" : "Ag1TextCodeSmall", line.Text, ink);
        if (line.Kind is DiffLineKind.Gap or DiffLineKind.Note)
        {
            text.LineHeight = 20;
        }
        else
        {
            ReadingType.Small(text, codeLine: true);
        }
        text.IsTextSelectionEnabled = false;
        text.TextWrapping = TextWrapping.NoWrap;
        text.VerticalAlignment = VerticalAlignment.Center;
        if (hue is not null && Application.Current.Resources[hue] is SolidColorBrush counts)
        {
            row.Background = new SolidColorBrush(counts.Color with { A = Wash });
        }

        Grid.SetColumn(text, 1);
        row.Children.Add(mark);
        row.Children.Add(text);
        // The text, not its layout grid, is exposed to a screen reader. Announce the
        // change and its contents together, without also reading a disconnected sign.
        AutomationProperties.SetAccessibilityView(mark, AccessibilityView.Raw);
        AutomationProperties.SetName(text, line.Kind switch
        {
            DiffLineKind.Added => "Added: " + line.Text,
            DiffLineKind.Removed => "Removed: " + line.Text,
            _ => line.Text,
        });
        return row;
    }

    /// <summary>A box of diff lines that scrolls sideways when a line is longer than it, every line's wash as wide as the box or more.</summary>
    public static ScrollViewer Sideways(StackPanel lines)
    {
        ArgumentNullException.ThrowIfNull(lines);
        var box = new ScrollViewer
        {
            Content = lines,
            HorizontalScrollMode = ScrollMode.Auto,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Auto,
            VerticalScrollMode = ScrollMode.Disabled,
            VerticalScrollBarVisibility = ScrollBarVisibility.Disabled,
            IsVerticalRailEnabled = false,
            ZoomMode = ZoomMode.Disabled,
        };
        box.SizeChanged += (_, args) => lines.MinWidth = args.NewSize.Width;
        return box;
    }
}
