using Ag1.Desktop.Presentation.Spinner;

namespace Ag1.Desktop.Tests.Spinner;

/// <summary>
/// The tesseract the spinner draws (the owner's reference, <c>build/icon/tesseract/preview.html</c>): its rest pose is the app icon's
/// geometry as <c>tesseract.py</c> draws it, every move ends on that pose, and its tones put the light in the far cell.
/// </summary>
public sealed class TesseractFigureTests
{
    private const double D = 8.0 / 3.0;

    [Fact]
    public void The_figure_has_16_corners_and_32_edges_each_joining_corners_that_differ_in_one_coordinate()
    {
        var figure = new TesseractFigure();

        Assert.Equal(16, figure.Corners.Length);
        Assert.Equal(32, figure.Edges.Length);
        var seen = new HashSet<(int, int)>();
        foreach (TesseractEdge edge in figure.Edges)
        {
            int differ = edge.A ^ edge.B;
            Assert.True(differ != 0 && (differ & (differ - 1)) == 0, $"{edge.A} and {edge.B} differ in more than one coordinate");
            Assert.True(seen.Add((Math.Min(edge.A, edge.B), Math.Max(edge.A, edge.B))));
        }

        // Each corner meets four edges, one along each axis.
        for (int corner = 0; corner < 16; corner++)
        {
            Assert.Equal(4, seen.Count(pair => pair.Item1 == corner || pair.Item2 == corner));
        }
    }

    [Fact]
    public void The_rest_pose_is_the_icons_geometry_inner_to_outer_5_to_11_and_its_hexagons_corners_where_the_generator_puts_them()
    {
        var figure = new TesseractFigure();

        // tesseract.py's named corners of each cell, and the angle each lies at from the centre (screen y down): T straight up.
        (string Name, int X, int Y, int Z, double Degrees)[] named =
        [
            ("T", -1, -1, 1, -90), ("UR", 1, -1, 1, -30), ("LR", 1, -1, -1, 30), ("B", 1, 1, -1, 90), ("LL", -1, 1, -1, 150), ("UL", -1, 1, 1, -150),
        ];
        foreach (int w in (int[])[1, -1])
        {
            double f = D / (D - w);
            foreach ((string name, int x, int y, int z, double degrees) in named)
            {
                TesseractCorner corner = figure.Corners[Index(x, y, z, w)];

                // The generator's own formula, in the figure's units.
                Assert.Equal((x - y) * Math.Sqrt(3) / 2 * f, corner.U, 12);
                Assert.Equal((((x + y) / 2.0) - z) * f, corner.V, 12);
                Assert.Equal(2 * f, Math.Sqrt((corner.U * corner.U) + (corner.V * corner.V)), 12);
                Assert.True(Math.Abs(Math.Atan2(corner.V, corner.U) * 180 / Math.PI - degrees) < 1e-9, $"{name} of the cell at w = {w}");
            }

            // The nearest and farthest corners of each cell fall on the centre.
            Assert.Equal(0, figure.Corners[Index(1, 1, 1, w)].U, 12);
            Assert.Equal(0, figure.Corners[Index(1, 1, 1, w)].V, 12);
            Assert.Equal(0, figure.Corners[Index(-1, -1, -1, w)].U, 12);
        }

        double outer = figure.Corners[Index(-1, -1, 1, 1)].V;
        double inner = figure.Corners[Index(-1, -1, 1, -1)].V;
        Assert.Equal(5.0 / 11.0, inner / outer, 12);

        // In the box, the outer hexagon's corner is 0.38 of the box from the centre.
        Assert.Equal(0.3776, -outer * TesseractLayout.UnitOfBox, 9);
    }

    [Theory]
    [InlineData(0, 1)]
    [InlineData(0, -1)]
    [InlineData(1, 1)]
    [InlineData(1, -1)]
    [InlineData(2, 1)]
    [InlineData(2, -1)]
    public void A_quarter_turn_about_each_axis_maps_the_edges_onto_themselves(int axis, int sign)
    {
        Assert.True(Segments.Distance(TesseractPose.Rest, new TesseractPose(0, axis, sign * TesseractPose.Quarter)) < 1e-9);

        // Halfway it is somewhere else, so the comparison can fail.
        Assert.True(Segments.Distance(TesseractPose.Rest, new TesseractPose(0, axis, sign * TesseractPose.Quarter / 2)) > 0.1);
    }

    [Fact]
    public void The_quarter_fold_maps_the_edges_and_their_tones_onto_themselves()
    {
        Assert.True(Segments.Distance(TesseractPose.Rest, new TesseractPose(TesseractPose.Quarter, -1, 0)) < 1e-9);
        Assert.True(Segments.Distance(TesseractPose.Rest, new TesseractPose(TesseractPose.Quarter / 2, -1, 0)) > 0.1);
    }

    [Fact]
    public void The_far_cells_facing_edges_are_the_lightest_and_the_near_cells_back_edges_the_darkest()
    {
        var figure = new TesseractFigure();
        TesseractEdge[] edges = figure.Edges.ToArray();

        // Drawn darkest first.
        Assert.Equal(edges.OrderBy(static edge => edge.Shade).Select(static edge => edge.Shade), edges.Select(static edge => edge.Shade));

        // The three lightest meet at the far cell's corner nearest us; the three darkest at the near cell's corner farthest from us.
        int farFront = Index(1, 1, 1, -1);
        int nearBack = Index(-1, -1, -1, 1);
        Assert.All(edges[^3..], edge => Assert.True(Cell(edge) == -1 && (edge.A == farFront || edge.B == farFront)));
        Assert.All(edges[..3], edge => Assert.True(Cell(edge) == 1 && (edge.A == nearBack || edge.B == nearBack)));
        Assert.True(edges[^4].Shade < edges[^1].Shade && edges[3].Shade > edges[0].Shade);

        // Every edge of the far cell is lighter than every edge of the near cell.
        Assert.True(edges.Where(static edge => Cell(edge) == -1).Min(static edge => edge.Shade) > edges.Where(static edge => Cell(edge) == 1).Max(static edge => edge.Shade));

        // Inks are shares of the reference's tone range, 88 to 255 (the tertiary grey to the primary text colour in the app): at rest
        // the lightest is the reference's 241 and the darkest its 89.
        Assert.All(edges, static edge => Assert.InRange(edge.Ink, 0, 1));
        Assert.Equal(241, Math.Round(88 + (edges[^1].Ink * 167)));
        Assert.Equal(89, Math.Round(88 + (edges[0].Ink * 167)));
    }

    [Fact]
    public void The_figure_allocates_nothing_once_made()
    {
        var figure = new TesseractFigure();
        figure.Pose(new TesseractPose(0.3, 1, 0.2));

        // 2026-12-11: in about one full run of the suite in ten, a few kilobytes were counted on this thread during the thousand poses
        // (3,152 and 5,832), never alone in twenty runs, nor in 600 windows of a thousand under forced collections of every generation:
        // Pose is arithmetic over fixed arrays, so they are the runtime's, beside the tests running in parallel. Pose does the same work
        // every time, so an allocation of its own is counted in every window; the figure must show a window of none in three.
        long[] counted = new long[3];
        for (int window = 0; window < counted.Length; window++)
        {
            long before = GC.GetAllocatedBytesForCurrentThread();
            for (int index = 0; index < 1_000; index++)
            {
                figure.Pose(new TesseractPose(index * 0.001, index % 3, index * 0.0015));
            }

            counted[window] = GC.GetAllocatedBytesForCurrentThread() - before;
            if (counted[window] == 0)
            {
                return;
            }
        }

        Assert.Fail("A thousand poses allocated in every window: " + string.Join(", ", counted) + " bytes.");
    }

    internal static int Index(int x, int y, int z, int w) => (x > 0 ? 1 : 0) | (y > 0 ? 2 : 0) | (z > 0 ? 4 : 0) | (w > 0 ? 8 : 0);

    /// <summary>The cell an edge lies in, by its w: 1 the near cell, -1 the far cell, 0 an edge along w between them.</summary>
    private static int Cell(TesseractEdge edge)
    {
        int a = TesseractFigure.Coordinate(edge.A, 3);
        return a == TesseractFigure.Coordinate(edge.B, 3) ? a : 0;
    }
}
