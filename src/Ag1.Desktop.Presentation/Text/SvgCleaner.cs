using System.Globalization;
using System.Text;
using System.Xml;
using System.Xml.Linq;

namespace Ag1.Desktop.Presentation.Text;

/// <summary>
/// Makes a model's SVG drawing safe to show (plan §7.9): a model's SVG is untrusted, so it is read with no document type and
/// within fixed caps, cut down to what Direct2D's SVG renderer draws and nothing that reaches outside the drawing, and given
/// the one size the transcript draws it at, no larger than <see cref="MaxWidth"/> by <see cref="MaxHeight"/>. What cannot be
/// shown comes back with one plain sentence instead, so the view shows the drawing's code under it.
/// </summary>
public static class SvgCleaner
{
    /// <summary>The longest source read, in characters.</summary>
    public const int MaxSourceCharacters = 256 * 1024;

    /// <summary>The most elements a drawing may have.</summary>
    public const int MaxElements = 5_000;

    /// <summary>The deepest nesting of elements, the root counted as one.</summary>
    public const int MaxDepth = 32;

    /// <summary>The longest base64 of an image held in the drawing, in characters.</summary>
    public const int MaxImageBase64Characters = 512 * 1024;

    /// <summary>The most elements drawing it may take once every <c>use</c> and <c>url(#id)</c> is followed.</summary>
    public const int MaxDrawnElements = 50_000;

    /// <summary>The most runs of text a drawing may have, each drawn as its own piece of text (D-P8-82).</summary>
    public const int MaxTextRuns = 1_000;

    /// <summary>The most characters of text a drawing may have (D-P8-82).</summary>
    public const int MaxTextCharacters = 20_000;

    /// <summary>The widest a drawing is shown, in device-independent pixels.</summary>
    public const double MaxWidth = 640;

    /// <summary>The tallest a drawing is shown, in device-independent pixels.</summary>
    public const double MaxHeight = 480;

    /// <summary>The size of a drawing that says none, as browsers give it.</summary>
    public const double DefaultWidth = 300;

    /// <summary>The size of a drawing that says none, as browsers give it.</summary>
    public const double DefaultHeight = 150;

    /// <summary>Said of a drawing that could not be read.</summary>
    public const string Unreadable = "This drawing could not be shown, so its code is below.";

    /// <summary>Said of a drawing over a cap.</summary>
    public const string TooLarge = "This drawing is too large to show, so its code is below.";

    /// <summary>Said under a drawing some of whose text is left out, such as text along a path (D-P8-82).</summary>
    public const string TextLeftOut = "Some text in this drawing could not be placed, so it is left out.";

    /// <summary>Said of a drawing that nothing was left of once cleaned.</summary>
    public const string NothingSafe = "Nothing in this drawing could be shown safely, so its code is below.";

    // A length or a viewBox's size outside these bounds is read as not given, so no size computed from them overflows.
    private const double Smallest = 1e-6;
    private const double Largest = 1e9;

    /// <summary>Cleans <paramref name="source"/>, a model's SVG document.</summary>
    public static SvgDrawing Clean(string source)
    {
        ArgumentNullException.ThrowIfNull(source);
        if (source.Length > MaxSourceCharacters)
        {
            return Refused(TooLarge, droppedText: false);
        }

        XElement? root;
        bool tooLarge;
        try
        {
            root = SvgReader.Read(source.Trim(), out tooLarge);
        }
        catch (XmlException)
        {
            return Refused(Unreadable, droppedText: false);
        }

        if (tooLarge)
        {
            return Refused(TooLarge, droppedText: false);
        }

        if (root is null || root.Name.LocalName is not "svg" || !SvgPruner.IsSvg(root.Name))
        {
            return Refused(Unreadable, droppedText: false);
        }

        // Styles first, written as attributes, so the pruner checks what they set as it checks any attribute (D-P8-82).
        SvgStyles.Apply(root);
        var pruner = new SvgPruner();
        XElement? cleaned = pruner.Clean(root);
        if (pruner.TooLarge)
        {
            return Refused(TooLarge, droppedText: false);
        }

        if (cleaned is null)
        {
            return Refused(NothingSafe, droppedText: false);
        }

        ((double X, double Y, double Width, double Height) box, double width, double height) = Size(root, cleaned);
        var text = SvgTextReader.Read(root, box.Width, box.Height);
        if (text.TooLarge)
        {
            return Refused(TooLarge, text.LeftOut);
        }

        if (!SvgPruner.Draws(cleaned) && text.Texts.Count == 0)
        {
            return Refused(NothingSafe, text.LeftOut);
        }

        if (!SvgReferences.AreBounded(cleaned))
        {
            return Refused(TooLarge, text.LeftOut);
        }

        return new SvgDrawing(Bytes(cleaned), width, height, null, text.LeftOut)
        {
            Texts = text.Texts,
            View = SvgMatrix.ViewBox(box, width, height, (string?)cleaned.Attribute("preserveAspectRatio")),
            File = text.Texts.Count == 0 ? Bytes(cleaned) : Bytes(SvgTextFile.With(cleaned, text.Texts)),
        };
    }
    private static SvgDrawing Refused(string problem, bool droppedText) => new(null, 0, 0, problem, droppedText);

    /// <summary>
    /// The size to show the drawing at, written on the cleaned root with a viewBox that scales its content to it: its own
    /// width and height in pixels, else its viewBox's, else the default, scaled down to fit the most shown. Also the viewBox.
    /// </summary>
    private static ((double X, double Y, double Width, double Height) Box, double Width, double Height) Size(XElement source, XElement cleaned)
    {
        double? width = Length((string?)source.Attribute("width"));
        double? height = Length((string?)source.Attribute("height"));
        string? viewBox = (string?)source.Attribute("viewBox");
        double w;
        double h;
        if (ViewBox(viewBox) is { } box)
        {
            double ratio = box.Width / box.Height;
            w = width ?? (height is { } given ? given * ratio : box.Width);
            h = height ?? (width is { } wide ? wide / ratio : box.Height);
        }
        else
        {
            w = width ?? DefaultWidth;
            h = height ?? DefaultHeight;
            box = (0, 0, w, h);
            viewBox = string.Join(' ', "0", "0", w.ToString(CultureInfo.InvariantCulture), h.ToString(CultureInfo.InvariantCulture));
        }

        double scale = Math.Min(1, Math.Min(MaxWidth / w, MaxHeight / h));
        w = Math.Max(1, Math.Round(w * scale, 2));
        h = Math.Max(1, Math.Round(h * scale, 2));
        cleaned.SetAttributeValue("width", Format(w));
        cleaned.SetAttributeValue("height", Format(h));
        cleaned.SetAttributeValue("viewBox", viewBox);
        return (box, w, h);
    }
    /// <summary>A length in pixels, with no unit or <c>px</c>; null for any other unit, a percentage, or none.</summary>
    private static double? Length(string? text)
    {
        if (text is null)
        {
            return null;
        }

        string number = text.Trim();
        if (number.EndsWith("px", StringComparison.OrdinalIgnoreCase))
        {
            number = number[..^2].TrimEnd();
        }

        return Number(number) is { } value && value is >= Smallest and <= Largest ? value : null;
    }

    /// <summary>A viewBox when it is four numbers with a size inside the bounds; null otherwise.</summary>
    internal static (double X, double Y, double Width, double Height)? ViewBox(string? text)
    {
        string[] parts = text?.Split([' ', ',', '\t', '\r', '\n'], StringSplitOptions.RemoveEmptyEntries) ?? [];
        if (parts.Length != 4 || parts.Any(part => Number(part) is null))
        {
            return null;
        }

        double x = Number(parts[0])!.Value;
        double y = Number(parts[1])!.Value;
        double width = Number(parts[2])!.Value;
        double height = Number(parts[3])!.Value;
        return Math.Abs(x) <= Largest && Math.Abs(y) <= Largest && width is >= Smallest and <= Largest && height is >= Smallest and <= Largest ? (x, y, width, height) : null;
    }

    private static double? Number(string text) =>
        double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out double value) && double.IsFinite(value) ? value : null;

    private static string Format(double value) => value.ToString("0.##", CultureInfo.InvariantCulture);

    private static byte[] Bytes(XElement cleaned)
    {
        cleaned.SetAttributeValue(XNamespace.Xmlns + "xlink", SvgPruner.Xlink.NamespaceName);
        using var stream = new MemoryStream();
        var settings = new XmlWriterSettings { OmitXmlDeclaration = true, Encoding = new UTF8Encoding(false), Indent = false };
        using (var writer = XmlWriter.Create(stream, settings))
        {
            cleaned.WriteTo(writer);
        }

        return stream.ToArray();
    }
}
