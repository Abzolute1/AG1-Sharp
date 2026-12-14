using Ag1.Desktop.Presentation.Text;
using Microsoft.UI.Text;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Documents;
using Microsoft.UI.Xaml.Media;

namespace Ag1.Desktop.Views.Transcript;

/// <summary>
/// A run of a model's Markdown as native text (v11 stage B): strong text in Geist SemiBold's own file, emphasis, strikes, inline
/// code in Geist Mono, and links underlined in the text's own colour. A link is never followed by a click: it opens a small
/// flyout that shows where it goes, with Open and Copy (<see cref="LinkFlyout"/>). A line break the model wrote is a line break.
/// </summary>
internal static class InlineText
{
    /// <summary>The inlines of <paramref name="run"/>, ready to add to a paragraph or a text block.</summary>
    /// <param name="run">The run.</param>
    /// <param name="owner">The element the text is in, where a link's flyout opens.</param>
    /// <param name="linkId">The automation id a link takes; null where links are words only, as in a plan.</param>
    public static IReadOnlyList<Inline> Of(MarkdownRun run, FrameworkElement owner, string? linkId)
    {
        ArgumentNullException.ThrowIfNull(run);
        var inlines = new List<Inline>();
        string[] lines = run.Text.Split('\n');
        for (int index = 0; index < lines.Length; index++)
        {
            if (index > 0)
            {
                inlines.Add(new LineBreak());
            }

            if (lines[index].Length > 0)
            {
                inlines.Add(Styled(new Run { Text = lines[index] }, run));
            }
        }

        if (run.Target is not { } target || linkId is null)
        {
            return inlines;
        }

        var link = new Hyperlink
        {
            Foreground = Ui.Brush("Ag1ForegroundBrush"),
            UnderlineStyle = UnderlineStyle.Single,
        };
        foreach (Inline inline in inlines)
        {
            link.Inlines.Add(inline);
        }

        AutomationProperties.SetAutomationId(link, linkId);
        AutomationProperties.SetName(link, run.Text + ", " + LinkFlyout.Where(target));
        ToolTipService.SetToolTip(link, LinkFlyout.Where(target));
        link.Click += (sender, _) => LinkFlyout.Show(sender, owner, target);
        return [link];
    }

    /// <summary>Appends <paramref name="text"/> to the inlines of a run made by <see cref="Of"/>; false when a new line or a link needs them made again.</summary>
    public static bool TryExtend(IReadOnlyList<Inline> inlines, string text)
    {
        if (text.Contains('\n', StringComparison.Ordinal) || inlines.Count == 0 || inlines[^1] is not Run last)
        {
            return false;
        }

        last.Text += text;
        return true;
    }

    private static Run Styled(Run text, MarkdownRun run)
    {
        if (run.Code)
        {
            ReadingType.Inline(text);
            text.Foreground = Ui.Brush("Ag1ForegroundBrush");
        }
        else if (run.Bold)
        {
            ReadingType.Bold(text);
            text.FontWeight = FontWeights.SemiBold;
        }

        if (run.Italic)
        {
            text.FontStyle = Windows.UI.Text.FontStyle.Italic;
        }

        if (run.Strike)
        {
            text.TextDecorations = Windows.UI.Text.TextDecorations.Strikethrough;
            text.Foreground = Ui.Brush("Ag1MutedForegroundBrush");
        }

        return text;
    }

    /// <summary>Whether an inline is inline code, which a passage marks with the code surface behind it.</summary>
    public static bool IsCode(Inline inline) => inline is Run run && ReadingType.IsInlineCode(run);

    /// <summary>The brush of the surface behind inline code.</summary>
    public static Brush CodeSurface => Ui.Brush("Ag1CardBrush");
}
