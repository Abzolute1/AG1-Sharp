using System.Globalization;
using System.Text;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Windows.Foundation;

namespace Ag1.Installer.Views;

/// <summary>
/// In a sandbox only: what of the window's text is cut off, written to <c>layout.txt</c> in the sandbox each time it changes, for the
/// rig's check that nothing ever is. UI Automation gives a text's whole words and its box, not what was drawn of them; the window itself
/// knows. A text is cut when, laid out again without limits at its own width (or without wrapping, if it does not wrap), it needs more
/// room than it has and has no ellipsis to say so; the body is cut when its content is taller than its view.
/// </summary>
internal static class LayoutReport
{
    private const double Slack = 1;

    /// <summary>The faults under <paramref name="root"/> now, one a line; empty when there are none.</summary>
    public static string Faults(FrameworkElement root, ScrollViewer body)
    {
        var faults = new StringBuilder();
        if (body.ExtentHeight > body.ViewportHeight + Slack)
        {
            faults.Append(CultureInfo.InvariantCulture, $"setup.body: its content is {body.ExtentHeight - body.ViewportHeight:0.#} taller than its view\n");
        }

        foreach (TextBlock text in Texts(root))
        {
            if (Mangled(text.Text))
            {
                faults.Append(Name(text)).Append(": its words are UTF-8 read as another code page\n");
            }

            if (Cut(text) is { } fault)
            {
                faults.Append(Name(text)).Append(": ").Append(fault).Append('\n');
            }
        }

        return faults.ToString();
    }

    /// <summary>Writes <see cref="Faults"/> to <paramref name="file"/> when they differ from what it holds.</summary>
    public static void Keep(FrameworkElement root, ScrollViewer body, string file, Func<string> more, ref string? last)
    {
        if (root.ActualWidth <= 0)
        {
            return;
        }

        string faults = "page " + (root.FindName("Heading") is TextBlock heading ? heading.Text : string.Empty) + "\n" + Faults(root, body) + more();
        if (string.Equals(faults, last, StringComparison.Ordinal))
        {
            return;
        }

        last = faults;
        File.WriteAllText(file, faults);
    }

    /// <summary>Whether <paramref name="words"/> hold UTF-8 that was read as Windows-1252 and written back: a dot, a quote, an ellipsis gone to Â or â€.</summary>
    private static bool Mangled(string words) => words.Contains("\u00C2\u00B7", StringComparison.Ordinal) || words.Contains("\u00E2\u20AC", StringComparison.Ordinal) || words.Contains('\u00C3', StringComparison.Ordinal);

    private static string? Cut(TextBlock text)
    {
        if (text.TextTrimming != TextTrimming.None || string.IsNullOrEmpty(text.Text) || text.ActualWidth <= 0)
        {
            // An ellipsis marks what a trimmed text leaves out; an empty one has nothing to cut.
            return null;
        }

        bool wraps = text.TextWrapping != TextWrapping.NoWrap;
        var probe = new TextBlock
        {
            Text = text.Text,
            FontFamily = text.FontFamily,
            FontSize = text.FontSize,
            FontWeight = text.FontWeight,
            FontStyle = text.FontStyle,
            FontStretch = text.FontStretch,
            CharacterSpacing = text.CharacterSpacing,
            LineHeight = text.LineHeight,
            LineStackingStrategy = text.LineStackingStrategy,
            TextLineBounds = text.TextLineBounds,
            OpticalMarginAlignment = text.OpticalMarginAlignment,
            Padding = text.Padding,
            TextWrapping = text.TextWrapping,
        };
        // Laid out at its width less than a pixel wider: its width is its own measure rounded to pixels, at which its last word may wrap.
        probe.Measure(new Size(wraps ? text.ActualWidth + Slack : double.PositiveInfinity, double.PositiveInfinity));
        Size needs = probe.DesiredSize;
        if (needs.Width > text.ActualWidth + Slack)
        {
            return string.Create(CultureInfo.InvariantCulture, $"needs {needs.Width:0.#} wide, has {text.ActualWidth:0.#}, no ellipsis");
        }

        return needs.Height > text.ActualHeight + Slack
            ? string.Create(CultureInfo.InvariantCulture, $"needs {needs.Height:0.#} high, has {text.ActualHeight:0.#}, no ellipsis")
            : null;
    }

    /// <summary>Every text shown under <paramref name="element"/>: itself and its ancestors visible.</summary>
    private static IEnumerable<TextBlock> Texts(DependencyObject element)
    {
        if (element is UIElement { Visibility: Visibility.Collapsed })
        {
            yield break;
        }

        if (element is TextBlock text)
        {
            yield return text;
        }

        int count = VisualTreeHelper.GetChildrenCount(element);
        for (int index = 0; index < count; index++)
        {
            foreach (TextBlock child in Texts(VisualTreeHelper.GetChild(element, index)))
            {
                yield return child;
            }
        }
    }

    private static string Name(TextBlock text)
    {
        string id = AutomationProperties.GetAutomationId(text);
        string words = text.Text.Length > 40 ? text.Text[..40] + "…" : text.Text;
        return (string.IsNullOrEmpty(id) ? text.Name : id) + " \"" + words.Replace('\n', ' ') + "\"";
    }
}
