using Ag1.Desktop.Presentation.Pages;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;

namespace Ag1.Desktop.Views.Settings;

/// <summary>
/// A row's state in words, with no colour (the owner's "no green dots", 2026-11-24): a fine state in the row line's quiet colour
/// ("Connected", "Fits on the graphics card"); a problem ("Too large for the graphics card", "Key not accepted", a failed test) in the
/// primary text colour after a 16 px outline mark drawn in the foreground, like every other icon of Settings.
/// </summary>
internal sealed class StateLine : Grid
{
    private readonly Microsoft.UI.Xaml.Shapes.Path _mark = SettingsParts.ProblemMark();

    public StateLine(TextBlock words)
    {
        ArgumentNullException.ThrowIfNull(words);
        Words = words;
        // No column spacing: a collapsed mark would still leave it before a fine line. The mark carries its own 8 px instead.
        ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        _mark.VerticalAlignment = VerticalAlignment.Top;
        _mark.Margin = new Thickness(0, 2, 8, 0);
        Children.Add(_mark);
        SetColumn(words, 1);
        Children.Add(words);
        Show(StateTone.None);
    }

    /// <summary>The words of the line; set by the row.</summary>
    public TextBlock Words { get; }

    /// <summary>Sets the words and how they read.</summary>
    public void Show(string words, StateTone tone)
    {
        Words.Text = words;
        Show(tone);
    }

    /// <summary>How the words read: the mark and the primary colour for a problem, the muted colour otherwise.</summary>
    public void Show(StateTone tone)
    {
        bool problem = tone == StateTone.Problem;
        _mark.Visibility = problem ? Visibility.Visible : Visibility.Collapsed;
        if (problem)
        {
            Words.Foreground = SettingsParts.Brush("Ag1ForegroundBrush");
        }
        else
        {
            // The row line's own quiet colour, as every other row line of the page.
            Words.ClearValue(TextBlock.ForegroundProperty);
        }

        AutomationProperties.SetItemStatus(Words, problem ? "needs attention" : string.Empty);
    }
}
