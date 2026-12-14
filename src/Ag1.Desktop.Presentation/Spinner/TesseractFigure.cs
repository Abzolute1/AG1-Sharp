namespace Ag1.Desktop.Presentation.Spinner;

/// <summary>
/// The tesseract the spinner draws, ported from the reference the owner approved (<c>build/icon/tesseract/preview.html</c>; the app
/// icon is drawn from the same coordinates by <c>tesseract.py</c>). Its 16 corners are (±1, ±1, ±1, ±1) and its 32 edges join the corners
/// that differ in one coordinate. A pose folds it in the plane of z and w, brings it to three dimensions by perspective along w with
/// the eye at 8/3, turns it about one of the cube's axes, and sees it from (1, 1, 1) without perspective. Each edge's shade is lighter the
/// deeper it lies along w (the far cell, drawn smallest and inside, is the lightest) and lighter where it faces us; the edges are kept
/// darkest first, the order they are drawn in. It allocates nothing after it is made.
/// </summary>
public sealed class TesseractFigure
{
    /// <summary>The number of corners.</summary>
    public const int CornerCount = 16;

    /// <summary>The number of edges.</summary>
    public const int EdgeCount = 32;

    /// <summary>The eye's distance along w: the inner cube is to the outer as 5 is to 11, as on the icon.</summary>
    public const double EyeDistance = 8.0 / 3.0;

    private static readonly double Root3 = Math.Sqrt(3);
    private static readonly int[] Ends = MakeEnds();

    private readonly TesseractCorner[] _corners = new TesseractCorner[CornerCount];
    private readonly TesseractEdge[] _edges = new TesseractEdge[EdgeCount];

    /// <summary>Makes the figure in the rest pose.</summary>
    public TesseractFigure() => Pose(TesseractPose.Rest);

    /// <summary>The pose last given.</summary>
    public TesseractPose Current { get; private set; }

    /// <summary>The corners as seen in the current pose, by index: corner <c>i</c>'s coordinate on axis <c>a</c> is <see cref="Coordinate"/>.</summary>
    public ReadOnlySpan<TesseractCorner> Corners => _corners;

    /// <summary>The edges in the current pose, darkest first: the order they are drawn in, so the lighter lie over the darker.</summary>
    public ReadOnlySpan<TesseractEdge> Edges => _edges;

    /// <summary>Corner <paramref name="corner"/>'s coordinate on <paramref name="axis"/> (0 to 3 for x, y, z, w): 1 or -1.</summary>
    public static int Coordinate(int corner, int axis) => ((corner >> axis) & 1) == 1 ? 1 : -1;

    /// <summary>Puts the figure in <paramref name="pose"/>: every corner seen once, every edge's shade, the edges sorted darkest first.</summary>
    public void Pose(TesseractPose pose)
    {
        Current = pose;
        (double foldSin, double foldCos) = Math.SinCos(pose.Fold);
        (double turnSin, double turnCos) = pose.Axis >= 0 ? Math.SinCos(pose.Angle) : (0.0, 1.0);
        Span<double> r = stackalloc double[3];
        for (int index = 0; index < CornerCount; index++)
        {
            double p2 = Coordinate(index, 2);
            double p3 = Coordinate(index, 3);
            double z = (p2 * foldCos) - (p3 * foldSin);
            double w = (p2 * foldSin) + (p3 * foldCos);
            double f = EyeDistance / (EyeDistance - w);
            r[0] = Coordinate(index, 0);
            r[1] = Coordinate(index, 1);
            r[2] = z;
            if (pose.Axis >= 0)
            {
                int i = (pose.Axis + 1) % 3;
                int j = (pose.Axis + 2) % 3;
                double ri = r[i];
                double rj = r[j];
                r[i] = (ri * turnCos) - (rj * turnSin);
                r[j] = (ri * turnSin) + (rj * turnCos);
            }

            double x = r[0] * f;
            double y = r[1] * f;
            double zz = r[2] * f;
            _corners[index] = new TesseractCorner((x - y) * Root3 / 2, ((x + y) / 2) - zz, w, (r[0] + r[1] + r[2]) / Root3);
        }

        for (int edge = 0; edge < EdgeCount; edge++)
        {
            int a = Ends[2 * edge];
            int b = Ends[(2 * edge) + 1];
            TesseractCorner first = _corners[a];
            TesseractCorner second = _corners[b];
            double deep = Math.Clamp((1.15 - ((first.W + second.W) / 2)) / 2.3, 0, 1);
            double facing = Math.Clamp((((first.Toward + second.Toward) / 2) + 1.155) / 2.31, 0, 1);
            _edges[edge] = new TesseractEdge(a, b, deep * (0.4 + (0.6 * Math.Sqrt(facing))));
        }

        // Darkest first, ties in the edges' own order, as the reference's stable sort leaves them.
        for (int at = 1; at < EdgeCount; at++)
        {
            TesseractEdge moving = _edges[at];
            int to = at - 1;
            while (to >= 0 && _edges[to].Shade > moving.Shade)
            {
                _edges[to + 1] = _edges[to];
                to--;
            }

            _edges[to + 1] = moving;
        }
    }

    /// <summary>The 32 edges' corner pairs, in the reference's order: corners whose indices differ in one bit.</summary>
    private static int[] MakeEnds()
    {
        var ends = new int[2 * EdgeCount];
        int at = 0;
        for (int a = 0; a < CornerCount; a++)
        {
            for (int b = a + 1; b < CornerCount; b++)
            {
                int differ = a ^ b;
                if ((differ & (differ - 1)) == 0)
                {
                    ends[at++] = a;
                    ends[at++] = b;
                }
            }
        }

        return ends;
    }
}
