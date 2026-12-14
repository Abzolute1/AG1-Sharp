using Ag1.Desktop.Presentation.Text;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Automation.Peers;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;

namespace Ag1.Desktop.Views.Transcript;

/// <summary>
/// A drawing's text over its picture (images of 2026-12-04, D-P8-82): WinUI's SVG renderer draws no text, so each run the cleaner
/// read is a text block on a layer the size of the drawing, set in a font installed with Windows and placed by
/// <see cref="SvgTextLayout"/> where a browser would put it. The layer takes no clicks, so the picture under it still opens larger,
/// and is left out of what a screen reader walks through: the drawing's accessible name already says its words. A text block holds
/// plain characters only; nothing in it is read as markup or as a link.
/// </summary>
internal static class SvgLabels
{
    private static readonly Dictionary<SvgFontKind, FontFamily> Families = [];

    /// <summary>The layer of <paramref name="drawing"/>'s text, the drawing's own size; null when it shows no text.</summary>
    public static FrameworkElement? Layer(SvgDrawing drawing)
    {
        ArgumentNullException.ThrowIfNull(drawing);
        if (drawing.Texts.Count == 0)
        {
            return null;
        }

        var layer = new Canvas { Width = drawing.Width, Height = drawing.Height, IsHitTestVisible = false, UseLayoutRounding = false };
        AutomationProperties.SetAccessibilityView(layer, AccessibilityView.Raw);
        foreach (SvgText text in drawing.Texts)
        {
            double scale = SvgTextLayout.Scale(text, drawing.View);
            if (scale == 0)
            {
                continue;
            }

            List<TextBlock> blocks = [.. text.Runs.Select(run => Block(run, scale))];
            void Place()
            {
                IReadOnlyList<SvgMatrix> placed = SvgTextLayout.Place(text, drawing.View, [.. blocks.Select(Measure)]);
                for (int index = 0; index < placed.Count; index++)
                {
                    SvgMatrix m = placed[index];
                    blocks[index].RenderTransform = new MatrixTransform { Matrix = new Microsoft.UI.Xaml.Media.Matrix(m.A, m.B, m.C, m.D, m.E, m.F) };
                }
            }

            foreach (TextBlock block in blocks)
            {
                layer.Children.Add(block);

                // A block's size is known for certain once it is laid out in the window, its font's fallbacks found.
                block.SizeChanged += (_, _) => Place();
            }

            Place();
        }

        return layer;
    }

    /// <summary>The layer of <paramref name="drawing"/>'s text scaled into a box of <paramref name="width"/> by <paramref name="height"/>; null when it shows no text.</summary>
    public static FrameworkElement? Layer(SvgDrawing drawing, double width, double height) =>
        Layer(drawing) is { } layer ? new Viewbox { Child = layer, Width = width, Height = height, Stretch = Stretch.Uniform, IsHitTestVisible = false } : null;

    private static TextBlock Block(SvgTextRun run, double scale)
    {
        var block = new TextBlock
        {
            Text = run.Text,
            FontSize = SvgTextLayout.FontSize(run, scale),
            FontFamily = Family(run.Font),
            FontWeight = new Windows.UI.Text.FontWeight((ushort)run.Weight),
            FontStyle = run.Italic ? Windows.UI.Text.FontStyle.Italic : Windows.UI.Text.FontStyle.Normal,
            Foreground = new SolidColorBrush(Windows.UI.Color.FromArgb((byte)(run.Color >> 24), (byte)(run.Color >> 16), (byte)(run.Color >> 8), (byte)run.Color)),
            TextWrapping = TextWrapping.NoWrap,
            IsTextSelectionEnabled = false,
            IsHitTestVisible = false,
            IsTextScaleFactorEnabled = false,
            UseLayoutRounding = false,
        };

        // Measured once now, so the first frame already places it; laid out in the window, it is placed again if that differs.
        block.Measure(new Windows.Foundation.Size(double.PositiveInfinity, double.PositiveInfinity));
        return block;
    }

    /// <summary>A block's width and the distance from its top to its baseline, in pixels; a font's usual ascent until it is laid out.</summary>
    private static (double Width, double Baseline) Measure(TextBlock block) => (
        block.ActualWidth > 0 ? block.ActualWidth : block.DesiredSize.Width,
        block.BaselineOffset > 0 ? block.BaselineOffset : block.FontSize);

    private static FontFamily Family(SvgFontKind kind)
    {
        if (!Families.TryGetValue(kind, out FontFamily? family))
        {
            family = new FontFamily(kind switch
            {
                SvgFontKind.Serif => "Georgia, Cambria",
                SvgFontKind.Mono => "Cascadia Mono, Consolas",
                _ => "Segoe UI Variable Text, Segoe UI",
            });
            Families[kind] = family;
        }

        return family;
    }
}
