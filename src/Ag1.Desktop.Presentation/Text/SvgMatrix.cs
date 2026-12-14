using System.Globalization;
using System.Runtime.InteropServices;

namespace Ag1.Desktop.Presentation.Text;

/// <summary>
/// A 2D affine transform as SVG writes it, <c>matrix(a b c d e f)</c>: a point (x, y) goes to (a·x + c·y + e, b·x + d·y + f).
/// WinUI's <c>Matrix</c> has the same meaning with M11 = a, M12 = b, M21 = c, M22 = d, OffsetX = e, OffsetY = f.
/// </summary>
/// <param name="A">The x scale part.</param>
/// <param name="B">The y shear part.</param>
/// <param name="C">The x shear part.</param>
/// <param name="D">The y scale part.</param>
/// <param name="E">The x offset.</param>
/// <param name="F">The y offset.</param>
[StructLayout(LayoutKind.Auto)]
public readonly record struct SvgMatrix(double A, double B, double C, double D, double E, double F)
{
    /// <summary>The transform that changes nothing.</summary>
    public static SvgMatrix Identity { get; } = new(1, 0, 0, 1, 0, 0);

    /// <summary>The square root of the area this transform scales by: the scale a font size is multiplied by.</summary>
    public double Scale => Math.Sqrt(Math.Abs((A * D) - (B * C)));

    /// <summary>Whether every part is a finite number.</summary>
    public bool IsFinite => double.IsFinite(A) && double.IsFinite(B) && double.IsFinite(C) && double.IsFinite(D) && double.IsFinite(E) && double.IsFinite(F);

    /// <summary>A move by (x, y).</summary>
    public static SvgMatrix Translate(double x, double y) => new(1, 0, 0, 1, x, y);

    /// <summary>A scale by x across and y down.</summary>
    public static SvgMatrix Scaling(double x, double y) => new(x, 0, 0, y, 0, 0);

    /// <summary>
    /// The transform from a viewport's viewBox to the viewport (SVG 1.1 §7.8): <paramref name="box"/> into a box of
    /// <paramref name="width"/> by <paramref name="height"/>, aligned and fitted as <paramref name="preserveAspectRatio"/> says,
    /// <c>xMidYMid meet</c> when it says nothing readable.
    /// </summary>
    public static SvgMatrix ViewBox((double X, double Y, double Width, double Height) box, double width, double height, string? preserveAspectRatio)
    {
        double sx = width / box.Width;
        double sy = height / box.Height;
        string[] words = (preserveAspectRatio ?? string.Empty).Split([' ', '\t', '\r', '\n', ','], StringSplitOptions.RemoveEmptyEntries);
        int at = words.Length > 0 && string.Equals(words[0], "defer", StringComparison.Ordinal) ? 1 : 0;
        string align = words.Length > at ? words[at] : "xMidYMid";
        bool slice = words.Length > at + 1 && string.Equals(words[at + 1], "slice", StringComparison.Ordinal);
        if (string.Equals(align, "none", StringComparison.Ordinal))
        {
            return new SvgMatrix(sx, 0, 0, sy, -box.X * sx, -box.Y * sy);
        }

        if (align.Length != 8 || !align.StartsWith('x') || align[4] != 'Y')
        {
            align = "xMidYMid";
        }

        double scale = slice ? Math.Max(sx, sy) : Math.Min(sx, sy);
        double x = (-box.X * scale) + (Part(align.AsSpan(1, 3)) * (width - (box.Width * scale)));
        double y = (-box.Y * scale) + (Part(align.AsSpan(5, 3)) * (height - (box.Height * scale)));
        return new SvgMatrix(scale, 0, 0, scale, x, y);
    }

    /// <summary>
    /// The transform an SVG <c>transform</c> attribute says: a list of <c>matrix</c>, <c>translate</c>, <c>scale</c>, <c>rotate</c>,
    /// <c>skewX</c> and <c>skewY</c>, the last applied first. Null when it cannot be read, which SVG treats as no transform.
    /// </summary>
    public static SvgMatrix? Parse(string? text)
    {
        if (string.IsNullOrWhiteSpace(text))
        {
            return Identity;
        }

        SvgMatrix result = Identity;
        ReadOnlySpan<char> rest = text.AsSpan();
        while (true)
        {
            rest = rest.TrimStart(" \t\r\n,");
            if (rest.IsEmpty)
            {
                return result;
            }

            int open = rest.IndexOf('(');
            int close = rest.IndexOf(')');
            if (open <= 0 || close < open)
            {
                return null;
            }

            string name = rest[..open].Trim().ToString();
            double[]? numbers = Numbers(rest[(open + 1)..close]);
            if (numbers is null || One(name, numbers) is not { } item)
            {
                return null;
            }

            result = item.Then(result);
            rest = rest[(close + 1)..];
        }
    }

    /// <summary>This transform followed by <paramref name="next"/>: a point goes through this one first.</summary>
    public SvgMatrix Then(SvgMatrix next) => new(
        (A * next.A) + (B * next.C),
        (A * next.B) + (B * next.D),
        (C * next.A) + (D * next.C),
        (C * next.B) + (D * next.D),
        (E * next.A) + (F * next.C) + next.E,
        (E * next.B) + (F * next.D) + next.F);

    /// <summary>Where (x, y) goes.</summary>
    public (double X, double Y) Apply(double x, double y) => ((A * x) + (C * y) + E, (B * x) + (D * y) + F);

    /// <summary>The transform as SVG's <c>matrix(a b c d e f)</c>.</summary>
    public override string ToString() => string.Create(CultureInfo.InvariantCulture, $"matrix({A:R} {B:R} {C:R} {D:R} {E:R} {F:R})");

    private static double Part(ReadOnlySpan<char> word) => word switch
    {
        "Min" => 0,
        "Max" => 1,
        _ => 0.5,
    };

    private static double[]? Numbers(ReadOnlySpan<char> text)
    {
        var numbers = new List<double>(6);
        foreach (Range part in text.SplitAny(" \t\r\n,"))
        {
            ReadOnlySpan<char> word = text[part];
            if (word.IsEmpty)
            {
                continue;
            }

            if (numbers.Count == 6 || !double.TryParse(word, NumberStyles.Float, CultureInfo.InvariantCulture, out double value) || !double.IsFinite(value))
            {
                return null;
            }

            numbers.Add(value);
        }

        return [.. numbers];
    }

    private static SvgMatrix? One(string name, double[] n) => (name, n.Length) switch
    {
        ("matrix", 6) => new SvgMatrix(n[0], n[1], n[2], n[3], n[4], n[5]),
        ("translate", 1) => Translate(n[0], 0),
        ("translate", 2) => Translate(n[0], n[1]),
        ("scale", 1) => Scaling(n[0], n[0]),
        ("scale", 2) => Scaling(n[0], n[1]),
        ("rotate", 1) => Rotation(n[0]),
        ("rotate", 3) => Translate(-n[1], -n[2]).Then(Rotation(n[0])).Then(Translate(n[1], n[2])),
        ("skewX", 1) => new SvgMatrix(1, 0, Math.Tan(n[0] * Math.PI / 180), 1, 0, 0),
        ("skewY", 1) => new SvgMatrix(1, Math.Tan(n[0] * Math.PI / 180), 0, 1, 0, 0),
        _ => null,
    };

    private static SvgMatrix Rotation(double degrees)
    {
        double radians = degrees * Math.PI / 180;
        double cos = Math.Cos(radians);
        double sin = Math.Sin(radians);
        return new SvgMatrix(cos, sin, -sin, cos, 0, 0);
    }
}
