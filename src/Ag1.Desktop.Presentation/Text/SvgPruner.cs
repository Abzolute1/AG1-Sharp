using System.Buffers;
using System.Collections.Frozen;
using System.Xml.Linq;

namespace Ag1.Desktop.Presentation.Text;

/// <summary>
/// Keeps of a model's SVG only what Direct2D's SVG renderer draws and nothing that reaches outside the drawing (plan §7.9): the
/// elements and attributes of Microsoft's list of supported SVG features, each value free of anything that could fetch or run,
/// references only to the drawing's own ids, and images only as PNG or JPEG data held in the drawing itself. An element not
/// kept goes with everything inside it. See https://learn.microsoft.com/en-us/windows/win32/direct2d/svg-support.
/// </summary>
internal sealed class SvgPruner
{
    /// <summary>The SVG namespace.</summary>
    public static readonly XNamespace Svg = "http://www.w3.org/2000/svg";

    /// <summary>The XLink namespace, of the only href Direct2D reads.</summary>
    public static readonly XNamespace Xlink = "http://www.w3.org/1999/xlink";

    private static readonly FrozenSet<string> Elements = Set(
        "svg g defs use path rect circle ellipse line polyline polygon linearGradient radialGradient stop clipPath image", StringComparer.Ordinal);

    private static readonly FrozenSet<string> Drawn = Set("path rect circle ellipse line polyline polygon use image", StringComparer.Ordinal);


    private static readonly FrozenSet<string> Geometry = Set(
        "id transform x y width height rx ry cx cy r x1 y1 x2 y2 points d viewBox preserveAspectRatio clipPathUnits gradientUnits gradientTransform spreadMethod fx fy offset",
        StringComparer.Ordinal);

    private static readonly FrozenSet<string> Presentation = Set(
        "clip-path clip-rule color display fill fill-opacity fill-rule opacity overflow stop-color stop-opacity stroke stroke-dasharray stroke-dashoffset stroke-linecap stroke-linejoin stroke-miterlimit stroke-opacity stroke-width visibility",
        StringComparer.OrdinalIgnoreCase);

    private static readonly SearchValues<char> Identifier = SearchValues.Create("abcdefghijklmnopqrstuvwxyzABCDEFGHIJKLMNOPQRSTUVWXYZ0123456789_.-:");

    private static readonly string[] Unsafe = ["expression(", "javascript:", "@import", "/*"];

    private static readonly (string Prefix, byte[] Signature)[] Images =
    [
        ("data:image/png;base64,", [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A]),
        ("data:image/jpeg;base64,", [0xFF, 0xD8, 0xFF]),
    ];


    /// <summary>Whether an embedded image was over <see cref="SvgCleaner.MaxImageBase64Characters"/>.</summary>
    public bool TooLarge { get; private set; }

    /// <summary>Whether <paramref name="property"/> is a presentation attribute the renderer draws, in any case.</summary>
    public static bool IsPresentation(string property) => Presentation.Contains(property);

    /// <summary>Whether <paramref name="name"/> is in the SVG namespace, or in none, as models often write it.</summary>
    public static bool IsSvg(XName name) => name.Namespace == Svg || name.Namespace == XNamespace.None;

    /// <summary>Whether anything in <paramref name="element"/> draws.</summary>
    public static bool Draws(XElement element) => element.DescendantsAndSelf().Any(static e => Drawn.Contains(e.Name.LocalName));

    /// <summary>
    /// Whether a value is free of anything that could fetch or run: no <c>&lt;</c>, no escape, no script or import, and a
    /// <c>url(</c> only as the whole value <c>url(#id)</c>.
    /// </summary>
    public static bool IsSafe(string value)
    {
        if (value.Contains('<', StringComparison.Ordinal) || value.Contains('\\', StringComparison.Ordinal)
            || Unsafe.Any(word => value.Contains(word, StringComparison.OrdinalIgnoreCase)))
        {
            return false;
        }

        if (!value.Contains("url(", StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }

        string trimmed = value.Trim();
        if (!trimmed.StartsWith("url(", StringComparison.OrdinalIgnoreCase) || !trimmed.EndsWith(')'))
        {
            return false;
        }

        string inner = trimmed[4..^1].Trim();
        if (inner.Length >= 2 && inner[0] is '"' or '\'' && inner[^1] == inner[0])
        {
            inner = inner[1..^1];
        }

        return IsLocal(inner);
    }

    /// <summary>A reference to the drawing's own id: <c>#</c>, then a letter or <c>_</c>, then letters, digits, <c>_ . - :</c>.</summary>
    public static bool IsLocal(string reference) =>
        reference.Length >= 2 && reference[0] == '#' && (char.IsAsciiLetter(reference[1]) || reference[1] == '_')
        && reference.AsSpan(2).IndexOfAnyExcept(Identifier) < 0;

    /// <summary>The cleaned copy of <paramref name="source"/>, or null when it is not kept.</summary>
    public XElement? Clean(XElement source)
    {
        string name = source.Name.LocalName;
        if (!IsSvg(source.Name) || !Elements.Contains(name))
        {
            return null;
        }

        var copy = new XElement(Svg + name);
        foreach (XAttribute attribute in source.Attributes())
        {
            Keep(copy, attribute);
        }

        string? href = ((string?)source.Attribute(Xlink + "href") ?? (string?)source.Attribute("href"))?.Trim();
        if (name is "use" or "linearGradient" or "radialGradient" && href is not null && IsLocal(href))
        {
            copy.SetAttributeValue(Xlink + "href", href);
        }

        if ((name is "use" && copy.Attribute(Xlink + "href") is null) || (name is "image" && !Image(href, copy)))
        {
            return null;
        }

        foreach (XElement child in source.Elements())
        {
            if (Clean(child) is { } kept)
            {
                copy.Add(kept);
            }
        }

        return copy;
    }

    private static FrozenSet<string> Set(string names, StringComparer comparer) => names.Split(' ').ToFrozenSet(comparer);

    private static void Keep(XElement copy, XAttribute attribute)
    {
        string name = attribute.Name.LocalName;
        if (attribute.Name.Namespace != XNamespace.None)
        {
            return;
        }

        // A style attribute is gone by now: SvgStyles wrote what it sets as presentation attributes, which are checked here.
        if ((Geometry.Contains(name) || Presentation.Contains(name)) && IsSafe(attribute.Value))
        {
            copy.SetAttributeValue(name, attribute.Value);
        }
    }

    /// <summary>Keeps an image held in the drawing as PNG or JPEG data whose bytes are what they say; false drops the image.</summary>
    private bool Image(string? href, XElement copy)
    {
        if (href is null)
        {
            return false;
        }

        foreach ((string prefix, byte[] signature) in Images)
        {
            if (!href.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            string data = href[prefix.Length..];
            if (data.Length > SvgCleaner.MaxImageBase64Characters)
            {
                TooLarge = true;
                return false;
            }

            byte[] bytes = new byte[(data.Length / 4 * 3) + 3];
            if (!Convert.TryFromBase64String(data, bytes, out int written) || !bytes.AsSpan(0, written).StartsWith(signature))
            {
                return false;
            }

            copy.SetAttributeValue(Xlink + "href", prefix + Convert.ToBase64String(bytes, 0, written));
            return true;
        }

        return false;
    }
}
