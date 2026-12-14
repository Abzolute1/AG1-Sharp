using System.Collections.Frozen;
using System.Globalization;
using System.Xml.Linq;

namespace Ag1.Desktop.Presentation.Text;

/// <summary>
/// Reads the text of a model's drawing as plain data, since the drawing's renderer draws none (images of 2026-12-04, D-P8-82): each
/// <c>text</c> element drawn where the picture's shapes are, in a <c>g</c> or <c>svg</c> and nothing else, becomes an
/// <see cref="SvgText"/> with the transform of every element around it and its runs, each with its characters, position, font and
/// colour as SVG inherits them. Text that cannot be placed the way a browser places it is left out and said to be:
/// <c>textPath</c>, a position or rotation per character, vertical writing, paint that is not a colour, and text in an element that
/// is not drawn here (a link, a <c>switch</c>, a <c>foreignObject</c>) or that a <c>use</c> draws again.
/// </summary>
internal sealed class SvgTextReader
{
    private static readonly FrozenSet<string> NotDrawn = new[]
    {
        "defs", "clipPath", "mask", "pattern", "marker", "symbol", "linearGradient", "radialGradient", "title", "desc", "metadata", "style", "script", "filter",
    }.ToFrozenSet(StringComparer.Ordinal);

    private static readonly XName XlinkHref = SvgPruner.Xlink + "href";

    private static readonly string[] Positions = ["x", "y", "dx", "dy"];

    private readonly Dictionary<string, XElement> _ids = new(StringComparer.Ordinal);
    private readonly List<SvgText> _texts = [];
    private int _runs;
    private int _characters;

    private SvgTextReader(XElement root)
    {
        foreach (XElement element in root.DescendantsAndSelf())
        {
            if ((string?)element.Attribute("id") is { } id)
            {
                _ids.TryAdd(id, element);
            }
        }
    }

    /// <summary>The texts read, in the order they are drawn.</summary>
    public IReadOnlyList<SvgText> Texts => _texts;

    /// <summary>Whether some text could not be placed and is left out.</summary>
    public bool LeftOut { get; private set; }

    /// <summary>Whether the text has more runs or characters than the caps allow.</summary>
    public bool TooLarge { get; private set; }

    /// <summary>Reads the text of <paramref name="root"/>, whose styles are written as attributes, in a viewBox of <paramref name="width"/> by <paramref name="height"/>.</summary>
    public static SvgTextReader Read(XElement root, double width, double height)
    {
        var reader = new SvgTextReader(root);
        if (!IsNone(root))
        {
            SvgTextStyle style = new SvgTextStyle(width, height).With(root, reader.Gradient);
            reader.Children(root, SvgMatrix.Identity, style);
        }

        reader.LeftOut |= UsedAgain(root);
        return reader;
    }

    private static bool IsNone(XElement element) => string.Equals(((string?)element.Attribute("display"))?.Trim(), "none", StringComparison.Ordinal);

    private static bool HasText(XElement element) => element.DescendantsAndSelf().Any(static e => e.Name.LocalName is "text");

    private static SvgMatrix Local(XElement element) => SvgMatrix.Parse((string?)element.Attribute("transform")) ?? SvgMatrix.Identity;

    /// <summary>
    /// Whether a text cannot be placed as a browser places it: a <c>textPath</c>, an <c>x</c>, <c>y</c>, <c>dx</c> or <c>dy</c>
    /// with a length per character, a <c>rotate</c> that turns a character, or vertical writing.
    /// </summary>
    private static bool Unplaceable(XElement text) => text.DescendantsAndSelf().Any(static element =>
        element.Name.LocalName is "textPath"
        || Positions.Any(name => ((string?)element.Attribute(name))?.Split([' ', ',', '\t', '\r', '\n'], StringSplitOptions.RemoveEmptyEntries).Length > 1)
        || ((string?)element.Attribute("rotate"))?.Split([' ', ',', '\t', '\r', '\n'], StringSplitOptions.RemoveEmptyEntries)
            .Any(static angle => !double.TryParse(angle, NumberStyles.Float, CultureInfo.InvariantCulture, out double degrees) || degrees % 360 != 0) == true
        || ((string?)element.Attribute("writing-mode"))?.Trim() is { } mode && (mode.StartsWith("tb", StringComparison.Ordinal) || mode.StartsWith("vertical", StringComparison.Ordinal)));

    private void Children(XElement parent, SvgMatrix transform, SvgTextStyle style)
    {
        foreach (XElement child in parent.Elements())
        {
            Walk(child, transform, style);
        }
    }

    private void Walk(XElement element, SvgMatrix transform, SvgTextStyle style)
    {
        string name = element.Name.LocalName;
        if (TooLarge || (SvgPruner.IsSvg(element.Name) && (IsNone(element) || NotDrawn.Contains(name))))
        {
            return;
        }

        if (!SvgPruner.IsSvg(element.Name))
        {
            LeftOut |= HasText(element);
            return;
        }

        switch (name)
        {
            case "g":
                Children(element, Local(element).Then(transform), style.With(element, Gradient));
                break;
            case "svg":
                if (Viewport(element, style) is { } viewport)
                {
                    Children(element, viewport.Transform.Then(transform), (style with { Width = viewport.Width, Height = viewport.Height }).With(element, Gradient));
                }

                break;
            case "text":
                Text(element, Local(element).Then(transform), style.With(element, Gradient));
                break;
            default:
                LeftOut |= name is "foreignObject" ? element.HasElements : HasText(element);
                break;
        }
    }

    /// <summary>A nested <c>svg</c>'s viewport: the transform into it and the size a percentage inside it is of; null when it is not drawn.</summary>
    private static (SvgMatrix Transform, double Width, double Height)? Viewport(XElement svg, SvgTextStyle style)
    {
        double x = SvgLength.Parse((string?)svg.Attribute("x"), style.FontSize, style.Width) ?? 0;
        double y = SvgLength.Parse((string?)svg.Attribute("y"), style.FontSize, style.Height) ?? 0;
        double width = SvgLength.Parse((string?)svg.Attribute("width"), style.FontSize, style.Width) ?? style.Width;
        double height = SvgLength.Parse((string?)svg.Attribute("height"), style.FontSize, style.Height) ?? style.Height;
        if (width <= 0 || height <= 0)
        {
            return null;
        }

        return SvgCleaner.ViewBox((string?)svg.Attribute("viewBox")) is { } box
            ? (SvgMatrix.ViewBox(box, width, height, (string?)svg.Attribute("preserveAspectRatio")).Then(SvgMatrix.Translate(x, y)), box.Width, box.Height)
            : (SvgMatrix.Translate(x, y), width, height);
    }

    private void Text(XElement text, SvgMatrix transform, SvgTextStyle style)
    {
        if (style.Vertical || Unplaceable(text))
        {
            LeftOut = true;
            return;
        }

        var builder = new SvgTextBuilder();
        Collect(text, style, builder);
        IReadOnlyList<SvgTextChunk> chunks = builder.Finish();
        if (builder.Unknown)
        {
            LeftOut = true;
            return;
        }

        if (chunks.Count == 0)
        {
            return;
        }

        _runs += builder.Runs;
        _characters += builder.Characters;
        TooLarge = _runs > SvgCleaner.MaxTextRuns || _characters > SvgCleaner.MaxTextCharacters;
        _texts.Add(new SvgText(transform, chunks));
    }

    /// <summary>Gathers the characters of <paramref name="element"/> and of the <c>tspan</c> and <c>a</c> elements in it, in order.</summary>
    private void Collect(XElement element, SvgTextStyle style, SvgTextBuilder builder)
    {
        builder.Move(element, style);
        SvgTextBaseline baseline = style.BaselineIn(element);
        foreach (XNode node in element.Nodes())
        {
            if (node is XText characters)
            {
                builder.Add(characters.Value, style, baseline);
            }
            else if (node is XElement child && SvgPruner.IsSvg(child.Name) && child.Name.LocalName is "tspan" or "a" && !IsNone(child))
            {
                Collect(child, style.With(child, Gradient), builder);
            }
        }
    }

    /// <summary>The colour a gradient's paint stands for in text: its first stop's, its own stops or those of the gradient it takes them from.</summary>
    private uint? Gradient(string id)
    {
        _ids.TryGetValue(id, out XElement? gradient);
        for (int step = 0; step < 8 && gradient is not null && gradient.Name.LocalName is "linearGradient" or "radialGradient"; step++)
        {
            if (gradient.Elements().FirstOrDefault(static e => e.Name.LocalName is "stop") is { } stop)
            {
                uint color = SvgColor.Parse((string?)stop.Attribute("stop-color")) ?? SvgColor.Black;
                string? opacity = ((string?)stop.Attribute("stop-opacity"))?.Trim();
                return SvgColor.WithOpacity(color, double.TryParse(opacity, NumberStyles.Float, CultureInfo.InvariantCulture, out double alpha) ? alpha : 1);
            }

            string? href = ((string?)gradient.Attribute(XlinkHref) ?? (string?)gradient.Attribute("href"))?.Trim();
            gradient = href is ['#', .. var target] && _ids.TryGetValue(target, out XElement? next) ? next : null;
        }

        return null;
    }

    /// <summary>Whether a <c>use</c> draws text again, which is not drawn here: it refers to a text or to an element holding one.</summary>
    private static bool UsedAgain(XElement root)
    {
        var holding = new HashSet<string>(StringComparer.Ordinal);
        foreach (XElement text in root.Descendants().Where(static e => e.Name.LocalName is "text"))
        {
            foreach (XElement around in text.AncestorsAndSelf())
            {
                if ((string?)around.Attribute("id") is { } id)
                {
                    holding.Add(id);
                }
            }
        }

        return holding.Count > 0 && root.Descendants().Any(use =>
            use.Name.LocalName is "use" && ((string?)use.Attribute(XlinkHref) ?? (string?)use.Attribute("href"))?.Trim() is ['#', .. var target] && holding.Contains(target));
    }
}
