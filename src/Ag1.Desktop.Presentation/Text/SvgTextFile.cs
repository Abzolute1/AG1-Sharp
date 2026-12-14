using System.Globalization;
using System.Xml.Linq;

namespace Ag1.Desktop.Presentation.Text;

/// <summary>
/// The drawing as it is saved (images of 2026-12-04, D-P8-82): the cleaned drawing with its text written back as SVG text, so the
/// file shows its labels wherever it is opened. Each text is written from the plain data read from it, never copied from the
/// model's source: a <c>text</c> with its transform, then one <c>tspan</c> per run with its position, font and colour, its
/// characters escaped as XML escapes them. Text is written after every shape, so it is above them, as the app shows it.
/// </summary>
internal static class SvgTextFile
{
    /// <summary>A copy of <paramref name="cleaned"/> with <paramref name="texts"/> written at its end.</summary>
    public static XElement With(XElement cleaned, IReadOnlyList<SvgText> texts)
    {
        var copy = new XElement(cleaned);
        foreach (SvgText text in texts)
        {
            var element = new XElement(SvgPruner.Svg + "text", new XAttribute(XNamespace.Xml + "space", "preserve"));
            if (text.Transform != SvgMatrix.Identity)
            {
                element.SetAttributeValue("transform", text.Transform.ToString());
            }

            foreach (SvgTextChunk chunk in text.Chunks)
            {
                for (int at = 0; at < chunk.Runs.Count; at++)
                {
                    element.Add(Span(chunk, at));
                }
            }

            copy.Add(element);
        }

        return copy;
    }

    private static XElement Span(SvgTextChunk chunk, int at)
    {
        SvgTextRun run = chunk.Runs[at];
        var span = new XElement(SvgPruner.Svg + "tspan");
        if (at == 0)
        {
            Set(span, "x", chunk.X);
            Set(span, "y", chunk.Y);
        }

        Set(span, "dx", run.Dx == 0 ? null : run.Dx);
        Set(span, "dy", run.Dy == 0 ? null : run.Dy);
        Set(span, "font-size", run.FontSize);
        span.SetAttributeValue("font-family", run.Font switch
        {
            SvgFontKind.Serif => "Georgia, Cambria, serif",
            SvgFontKind.Mono => "'Cascadia Mono', Consolas, monospace",
            _ => "'Segoe UI Variable Text', 'Segoe UI', sans-serif",
        });
        span.SetAttributeValue("font-weight", run.Weight == 400 ? null : run.Weight.ToString(CultureInfo.InvariantCulture));
        span.SetAttributeValue("font-style", run.Italic ? "italic" : null);
        span.SetAttributeValue("fill", SvgColor.Hex(run.Color));
        Set(span, "fill-opacity", run.Color >> 24 == 0xFF ? null : Math.Round((run.Color >> 24) / 255d, 3));
        span.SetAttributeValue("text-anchor", chunk.Anchor switch
        {
            SvgTextAnchor.Middle => "middle",
            SvgTextAnchor.End => "end",
            _ => null,
        });
        span.SetAttributeValue("dominant-baseline", run.Baseline switch
        {
            SvgTextBaseline.Middle => "middle",
            SvgTextBaseline.Central => "central",
            SvgTextBaseline.Hanging => "hanging",
            SvgTextBaseline.TextTop => "text-before-edge",
            SvgTextBaseline.TextBottom => "text-after-edge",
            _ => null,
        });
        span.Value = run.Text;
        return span;
    }

    private static void Set(XElement element, string name, double? value) =>
        element.SetAttributeValue(name, value is { } number ? number.ToString("R", CultureInfo.InvariantCulture) : null);
}
