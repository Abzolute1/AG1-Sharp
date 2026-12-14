using System.Globalization;
using System.Xml.Linq;

namespace Ag1.Desktop.Presentation.Text;

/// <summary>
/// What a drawing's text inherits from the elements around it, as SVG inherits it: its paints, font, anchor, baseline and
/// visibility, with the opacity of every group around it multiplied in and the size of the viewport it is in.
/// </summary>
internal sealed record SvgTextStyle
{
    private static readonly XNamespace Xml = XNamespace.Xml;

    /// <summary>What text has when nothing around it says otherwise, in a viewport of <paramref name="width"/> by <paramref name="height"/>.</summary>
    public SvgTextStyle(double width, double height)
    {
        (Width, Height) = (width, height);
    }

    /// <summary>The fill: black unless something says otherwise.</summary>
    public SvgPaint Fill { get; init; } = SvgPaint.Of(SvgColor.Black);

    /// <summary>The stroke, which text is drawn in when it has no fill: none unless something says otherwise.</summary>
    public SvgPaint Stroke { get; init; } = SvgPaint.None;

    /// <summary>The colour <c>currentColor</c> stands for.</summary>
    public uint Color { get; init; } = SvgColor.Black;

    public double FillOpacity { get; init; } = 1;

    public double StrokeOpacity { get; init; } = 1;

    /// <summary>The opacity of every element around the text and of the text, multiplied.</summary>
    public double Opacity { get; init; } = 1;

    /// <summary>The font size in the drawing's units: 16, a browser's, unless something says otherwise.</summary>
    public double FontSize { get; init; } = 16;

    public int Weight { get; init; } = 400;

    public bool Italic { get; init; }

    public SvgFontKind Font { get; init; } = SvgFontKind.Sans;

    public SvgTextAnchor Anchor { get; init; } = SvgTextAnchor.Start;

    /// <summary>The dominant baseline, which SVG 2 inherits.</summary>
    public SvgTextBaseline Baseline { get; init; } = SvgTextBaseline.Alphabetic;

    /// <summary>Whether <c>visibility</c> hides it.</summary>
    public bool Hidden { get; init; }

    /// <summary>Whether <c>xml:space="preserve"</c> keeps its white space.</summary>
    public bool Preserve { get; init; }

    /// <summary>Whether a <c>writing-mode</c> sets it in vertical lines, which are not drawn.</summary>
    public bool Vertical { get; init; }

    /// <summary>The width of the viewport it is in, which a percentage across is of.</summary>
    public double Width { get; init; }

    /// <summary>The height of the viewport it is in, which a percentage down is of.</summary>
    public double Height { get; init; }

    /// <summary>
    /// The style of <paramref name="element"/>, inside an element of this style: what its attributes say, its styles already written
    /// as attributes, and what it does not say inherited. <paramref name="gradient"/> gives the colour a <c>url(#id)</c> paint stands for.
    /// </summary>
    public SvgTextStyle With(XElement element, Func<string, uint?> gradient)
    {
        SvgTextStyle style = this;
        if (Attribute(element, "color") is { } color && SvgColor.Parse(color) is { } read)
        {
            style = style with { Color = read };
        }

        double fontSize = SvgLength.FontSize(Keyword(element, "font-size"), FontSize) ?? FontSize;
        return style with
        {
            Fill = SvgPaint.Parse(Attribute(element, "fill"), gradient) ?? Fill,
            Stroke = SvgPaint.Parse(Attribute(element, "stroke"), gradient) ?? Stroke,
            FillOpacity = Fraction(Attribute(element, "fill-opacity")) ?? FillOpacity,
            StrokeOpacity = Fraction(Attribute(element, "stroke-opacity")) ?? StrokeOpacity,
            Opacity = Opacity * (Fraction(Attribute(element, "opacity")) ?? 1),
            FontSize = fontSize,
            Weight = WeightOf(Keyword(element, "font-weight")) ?? Weight,
            Italic = Keyword(element, "font-style") is { } italic ? italic is "italic" or "oblique" : Italic,
            Font = Family(Attribute(element, "font-family")) ?? Font,
            Anchor = Keyword(element, "text-anchor") switch
            {
                "start" => SvgTextAnchor.Start,
                "middle" => SvgTextAnchor.Middle,
                "end" => SvgTextAnchor.End,
                _ => Anchor,
            },
            Baseline = BaselineOf(Keyword(element, "dominant-baseline"), dominant: true) ?? Baseline,
            Hidden = Keyword(element, "visibility") is { } visibility ? visibility is "hidden" or "collapse" : Hidden,
            Preserve = (string?)element.Attribute(Xml + "space") is { } space ? string.Equals(space.Trim(), "preserve", StringComparison.Ordinal) : Preserve,
            Vertical = Keyword(element, "writing-mode") is { } mode ? mode.StartsWith("tb", StringComparison.Ordinal) || mode.StartsWith("vertical", StringComparison.Ordinal) : Vertical,
        };
    }

    /// <summary>The baseline the runs directly inside <paramref name="element"/> sit on: its <c>alignment-baseline</c>, else the dominant one.</summary>
    public SvgTextBaseline BaselineIn(XElement element) => BaselineOf(Keyword(element, "alignment-baseline"), dominant: false) ?? Baseline;

    /// <summary>The colour its characters are drawn in, alpha included: its fill, else its stroke, else unseen.</summary>
    public uint Ink()
    {
        if (Hidden)
        {
            return 0;
        }

        (SvgPaint paint, double opacity) = Fill.Kind is SvgPaintKind.None ? (Stroke, StrokeOpacity) : (Fill, FillOpacity);
        return paint.Kind switch
        {
            SvgPaintKind.Color => SvgColor.WithOpacity(paint.Color, opacity * Opacity),
            SvgPaintKind.Current => SvgColor.WithOpacity(Color, opacity * Opacity),
            _ => 0,
        };
    }

    /// <summary>The kind of font a <c>font-family</c> list asks for: the first family in it that is known; null when none is.</summary>
    public static SvgFontKind? Family(string? families)
    {
        foreach (string entry in (families ?? string.Empty).Split(','))
        {
            string name = entry.Trim().Trim('"', '\'').Trim().ToLowerInvariant();
            if (name is "monospace" or "ui-monospace" || Has(name, "mono", "courier", "consolas", "menlo", "monaco", "cascadia", "code", "fixed"))
            {
                return SvgFontKind.Mono;
            }

            if (name is "system-ui" or "ui-sans-serif" or "-apple-system" or "blinkmacsystemfont" or "cursive" or "fantasy"
                || Has(name, "sans", "arial", "helvetica", "segoe", "verdana", "tahoma", "inter", "roboto", "calibri", "trebuchet", "geist", "ubuntu", "lato", "candara"))
            {
                return SvgFontKind.Sans;
            }

            if (Has(name, "serif", "times", "georgia", "cambria", "garamond", "palatino", "baskerville", "book antiqua", "merriweather", "constantia"))
            {
                return SvgFontKind.Serif;
            }
        }

        return null;
    }

    private static bool Has(string name, params ReadOnlySpan<string> words)
    {
        foreach (string word in words)
        {
            if (name.Contains(word, StringComparison.Ordinal))
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>An attribute in no namespace, trimmed; null when it is not there.</summary>
    private static string? Attribute(XElement element, string name) => ((string?)element.Attribute(name))?.Trim();

    /// <summary>An attribute in no namespace that holds a keyword or a length, trimmed and in lower case; null when it is not there.</summary>
    private static string? Keyword(XElement element, string name) => Attribute(element, name)?.ToLowerInvariant();

    private static double? Fraction(string? text)
    {
        if (text is null)
        {
            return null;
        }

        bool percent = text.EndsWith('%');
        return double.TryParse(percent ? text[..^1] : text, NumberStyles.Float, CultureInfo.InvariantCulture, out double value) && double.IsFinite(value)
            ? Math.Clamp(percent ? value / 100 : value, 0, 1)
            : null;
    }

    private int? WeightOf(string? text) => text switch
    {
        null => null,
        "normal" => 400,
        "bold" => 700,
        "bolder" => Weight < 350 ? 400 : Weight < 550 ? 700 : 900,
        "lighter" => Weight < 550 ? 100 : Weight < 750 ? 400 : 700,
        _ => int.TryParse(text, NumberStyles.Integer, CultureInfo.InvariantCulture, out int weight) && weight is >= 1 and <= 1000 ? weight : null,
    };

    private static SvgTextBaseline? BaselineOf(string? text, bool dominant) => text switch
    {
        "auto" or "baseline" when !dominant => null,
        "auto" or "alphabetic" or "baseline" => SvgTextBaseline.Alphabetic,
        "middle" or "mathematical" => SvgTextBaseline.Middle,
        "central" => SvgTextBaseline.Central,
        "hanging" => SvgTextBaseline.Hanging,
        "text-before-edge" or "before-edge" or "text-top" => SvgTextBaseline.TextTop,
        "text-after-edge" or "after-edge" or "text-bottom" or "ideographic" => SvgTextBaseline.TextBottom,
        _ => null,
    };
}
