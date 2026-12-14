using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;

namespace Ag1.Desktop.Views.Transcript;

/// <summary>
/// The application's resources as the transcript's code-built views use them: brushes, styles and fonts by their keys, and the
/// few elements every block draws the same way. The brushes are the shared ones the theme fills, so a theme change reaches
/// every block without rebuilding it.
/// </summary>
internal static class Ui
{
    /// <summary>The icon font the app's glyphs come from.</summary>
    public static readonly FontFamily Icons = new("Segoe Fluent Icons");

    public static Brush Brush(string key) => (Brush)Application.Current.Resources[key];

    public static Style Style(string key) => (Style)Application.Current.Resources[key];

    public static FontFamily Font(string key) => (FontFamily)Application.Current.Resources[key];

    /// <summary>
    /// A text in one of the app's text styles; reading text and code take the type Settings → Appearance sets, and follow its changes
    /// (<see cref="ReadingType"/>).
    /// </summary>
    public static TextBlock Text(string style, string text = "", string? brush = null)
    {
        var block = new TextBlock { Style = Style(style), Text = text };
        _ = style switch
        {
            "Ag1TextBody" => ReadingType.Body(block),
            "Ag1TextCode" => ReadingType.Block(block),
            "Ag1TextCodeSmall" => ReadingType.Small(block),
            _ => block,
        };

        if (brush is not null)
        {
            block.Foreground = Brush(brush);
        }

        return block;
    }

    /// <summary>
    /// Code as it was written (the polish list of 2026-12-03): no ligatures and no contextual alternates, so that <c>-></c>, <c>!=</c> and
    /// <c>==</c> read as the characters they are.
    /// </summary>
    public static void Literal(DependencyObject text)
    {
        Microsoft.UI.Xaml.Documents.Typography.SetStandardLigatures(text, false);
        Microsoft.UI.Xaml.Documents.Typography.SetContextualLigatures(text, false);
        Microsoft.UI.Xaml.Documents.Typography.SetDiscretionaryLigatures(text, false);
        Microsoft.UI.Xaml.Documents.Typography.SetContextualAlternates(text, false);
    }

    /// <summary>A glyph of the icon font at <paramref name="size"/>, in <paramref name="brush"/>.</summary>
    public static FontIcon Glyph(char glyph, double size, string brush) => new()
    {
        FontFamily = Icons,
        Glyph = glyph.ToString(),
        FontSize = size,
        Foreground = Brush(brush),
        IsTextScaleFactorEnabled = false,
    };

    /// <summary>A border in the hairline colour around <paramref name="child"/>, v11's block: 1 px, radius 6, no fill.</summary>
    public static Border Block(UIElement child) => new()
    {
        BorderBrush = Brush("Ag1BorderBrush"),
        BorderThickness = new Thickness(1),
        CornerRadius = new CornerRadius(6),
        Child = child,
    };

    /// <summary>A 1 px rule in the hairline colour.</summary>
    public static Border Rule() => new() { Height = 1, Background = Brush("Ag1BorderBrush") };

    /// <summary>
    /// The mark of a model at work (2026-12-03): the tesseract spinner in a 16 px box that takes the 12 px place the broken ring had, so
    /// the line around it does not move. It moves while shown and motion is on, and rests on the icon's pose otherwise.
    /// </summary>
    public static Ag1.Desktop.Spinner.TesseractSpinner Spinner() => new()
    {
        Width = 12,
        Height = 12,
        Box = 16,
        VerticalAlignment = VerticalAlignment.Center,
    };
}
