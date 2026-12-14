using Ag1.Desktop.Theming;
using Microsoft.UI.Text;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Documents;
using Microsoft.UI.Xaml.Media;
using Windows.UI.Text;

namespace Ag1.Desktop.Views.Transcript;

/// <summary>
/// The conversation's and code's type as Settings → Appearance sets it (2026-12-03): every text the transcript draws is given its size,
/// line height and font here when it is made, and is marked with its role, so that a later change reaches it at once
/// (<see cref="Refresh"/> walks the window and its texts' runs and paragraphs). Reading text is the chosen text size at 1.6 lines;
/// headings step from it as the design's 24, 17, 15 and 13 px step from 15; code is the chosen code size at about 1.5 lines, commands,
/// paths and diffs a pixel smaller, in the chosen code font, joined into ligatures only when the owner asked for them. A block not drawn
/// yet takes the type in force when it is made.
/// </summary>
internal static class ReadingType
{
    /// <summary>The role a text was marked with: 0 for none.</summary>
    public static readonly DependencyProperty RoleProperty = DependencyProperty.RegisterAttached("Role", typeof(int), typeof(ReadingType), new PropertyMetadata(0));

    private const int Reading = 1;
    private const int Code = 2;
    private const int CodeRow = 3;
    private const int CodeSmall = 4;
    private const int InlineCode = 5;
    private const int Title = 6;
    private const int Strong = 7;
    private const int Heading = 10;

    /// <summary>The conversation's reading size, in pixels.</summary>
    public static double BodySize => LiveAppearance.Current.TextSize;

    /// <summary>The conversation's reading line, in pixels: 24 at 15.</summary>
    public static double BodyLine => Math.Round(BodySize * 1.6);

    /// <summary>Code's size, in pixels.</summary>
    public static double CodeSize => LiveAppearance.Current.CodeSize;

    /// <summary>Code's line, in pixels: 20 at 13.</summary>
    public static double CodeLine => Math.Round(CodeSize * 1.54);

    /// <summary>A reading text: a passage, a prompt, a step of a plan.</summary>
    public static T Body<T>(T element)
        where T : DependencyObject => Mark(element, Reading);

    /// <summary>A heading of <paramref name="level"/> (1 to 4 and more) in a passage.</summary>
    public static T HeadingOf<T>(T element, int level)
        where T : DependencyObject => Mark(element, Heading + Math.Clamp(level, 1, 4));

    /// <summary>A title in the reading size and the semibold weight, such as a plan's.</summary>
    public static T TitleOf<T>(T element)
        where T : DependencyObject => Mark(element, Title);

    /// <summary>A block of code.</summary>
    public static T Block<T>(T element)
        where T : DependencyObject => Mark(element, Code);

    /// <summary>A command, a path, a diff's line: a pixel under code's size, on code's line when <paramref name="codeLine"/>.</summary>
    public static T Small<T>(T element, bool codeLine = false)
        where T : DependencyObject => Mark(element, codeLine ? CodeRow : CodeSmall);

    /// <summary>Code inside a sentence: code's size and font.</summary>
    public static Run Inline(Run run) => Mark(run, InlineCode);

    /// <summary>Whether <paramref name="run"/> is code inside a sentence.</summary>
    public static bool IsInlineCode(Run run)
    {
        ArgumentNullException.ThrowIfNull(run);
        return run.GetValue(RoleProperty) is InlineCode;
    }

    /// <summary>Bold words inside a sentence: the interface font's semibold face, at the sentence's size.</summary>
    public static Run Bold(Run run) => Mark(run, Strong);

    /// <summary>Gives every marked text under <paramref name="root"/>, and every marked run and paragraph in them, the type in force.</summary>
    public static void Refresh(DependencyObject root)
    {
        ArgumentNullException.ThrowIfNull(root);
        Visit(root);
        int count = VisualTreeHelper.GetChildrenCount(root);
        for (int index = 0; index < count; index++)
        {
            Refresh(VisualTreeHelper.GetChild(root, index));
        }
    }

    private static T Mark<T>(T element, int role)
        where T : DependencyObject
    {
        element.SetValue(RoleProperty, role);
        Apply(element, role);
        return element;
    }

    private static void Visit(DependencyObject element)
    {
        if (element.GetValue(RoleProperty) is int role and > 0)
        {
            Apply(element, role);
        }

        IEnumerable<DependencyObject> inside = element switch
        {
            TextBlock text => text.Inlines,
            RichTextBlock rich => rich.Blocks.SelectMany(static block => block is Paragraph paragraph ? [paragraph, .. paragraph.Inlines] : new DependencyObject[] { block }),
            _ => [],
        };
        foreach (DependencyObject part in inside)
        {
            if (part.GetValue(RoleProperty) is int marked and > 0)
            {
                Apply(part, marked);
            }
        }
    }

    private static void Apply(DependencyObject element, int role)
    {
        if (role == Strong && element is TextElement words)
        {
            words.FontFamily = LiveAppearance.Interface(FontWeights.SemiBold);
            return;
        }

        double body = BodySize;
        double code = CodeSize;
        (double size, double line, FontWeight weight) = role switch
        {
            Heading + 1 => (body + 9, Math.Round((body + 9) * 1.34), FontWeights.SemiBold),
            Heading + 2 => (body + 2, BodyLine, FontWeights.SemiBold),
            Heading + 3 => (body, BodyLine, FontWeights.SemiBold),
            > Heading => (body - 2, Math.Round((body - 2) * 1.54), FontWeights.SemiBold),
            Title => (body, BodyLine, FontWeights.SemiBold),
            Code => (code, CodeLine, FontWeights.Normal),
            CodeRow => (code - 1, CodeLine, FontWeights.Normal),
            CodeSmall => (code - 1, Math.Round((code - 1) * 1.34), FontWeights.Normal),
            InlineCode => (code, 0d, FontWeights.Normal),
            _ => (body, BodyLine, FontWeights.Normal),
        };
        bool isCode = role is Code or CodeRow or CodeSmall or InlineCode;
        FontFamily family = isCode ? LiveAppearance.Code(weight) : LiveAppearance.Interface(weight);
        switch (element)
        {
            case TextBlock text:
                text.FontSize = size;
                text.FontFamily = family;
                text.LineHeight = line;
                break;
            case RichTextBlock rich:
                rich.FontSize = size;
                rich.FontFamily = family;
                rich.LineHeight = line;
                break;
            case Paragraph paragraph:
                paragraph.FontSize = size;
                paragraph.FontFamily = family;
                paragraph.LineHeight = line;
                break;
            case TextElement inline:
                inline.FontSize = size;
                inline.FontFamily = family;
                break;
        }

        if (isCode)
        {
            // Off unless the owner asked (the polish list of 2026-12-03): -> and != read as the characters they are.
            bool on = LiveAppearance.Current.Ligatures;
            Typography.SetStandardLigatures(element, on);
            Typography.SetContextualLigatures(element, on);
            Typography.SetDiscretionaryLigatures(element, false);
            Typography.SetContextualAlternates(element, on);
        }
    }
}
