using Ag1.Desktop.Presentation.Spinner;

namespace Ag1.Desktop.Tests.Spinner;

/// <summary>
/// A posed figure as the set of segments it draws, each with its shade, in no particular order, either way round, and with no
/// corner's identity: two poses look the same when their sets are equal, whichever corner went where.
/// </summary>
internal static class Segments
{
    public static List<(double U1, double V1, double U2, double V2, double Shade)> Of(TesseractPose pose)
    {
        var figure = new TesseractFigure();
        figure.Pose(pose);
        var list = new List<(double, double, double, double, double)>();
        foreach (TesseractEdge edge in figure.Edges)
        {
            TesseractCorner a = figure.Corners[edge.A];
            TesseractCorner b = figure.Corners[edge.B];
            list.Add((a.U, a.V, b.U, b.V, edge.Shade));
        }

        return list;
    }

    /// <summary>
    /// How far apart two poses' segment sets are: each segment of one is matched to its nearest unmatched segment of the other, either
    /// way round, and the largest difference in an end or a shade is the answer.
    /// </summary>
    public static double Distance(TesseractPose one, TesseractPose other)
    {
        var a = Of(one);
        var b = Of(other);
        bool[] used = new bool[b.Count];
        double most = 0;
        foreach (var segment in a)
        {
            int best = -1;
            double nearest = double.MaxValue;
            for (int index = 0; index < b.Count; index++)
            {
                if (!used[index] && Apart(segment, b[index]) < nearest)
                {
                    (best, nearest) = (index, Apart(segment, b[index]));
                }
            }

            used[best] = true;
            most = Math.Max(most, nearest);
        }

        return most;
    }

    private static double Apart((double U1, double V1, double U2, double V2, double Shade) a, (double U1, double V1, double U2, double V2, double Shade) b)
    {
        double same = Max(Math.Abs(a.U1 - b.U1), Math.Abs(a.V1 - b.V1), Math.Abs(a.U2 - b.U2), Math.Abs(a.V2 - b.V2));
        double swapped = Max(Math.Abs(a.U1 - b.U2), Math.Abs(a.V1 - b.V2), Math.Abs(a.U2 - b.U1), Math.Abs(a.V2 - b.V1));
        return Math.Max(Math.Min(same, swapped), Math.Abs(a.Shade - b.Shade));
    }

    private static double Max(double a, double b, double c, double d) => Math.Max(Math.Max(a, b), Math.Max(c, d));
}
