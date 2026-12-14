using Ag1.Desktop.Presentation.Spinner;
using Ag1.Testing;
using Microsoft.Extensions.Time.Testing;

namespace Ag1.Desktop.Tests.Spinner;

/// <summary>
/// The figure placed in the spinner's box (the owner's "we can't fail at basic linework", 2026-12-03): one line weight, whole device
/// pixels thick; corners placed once, so lines meet exactly; the upright edges of the rest pose on whole device pixels; nothing clips
/// at any size, scale or moment of the score; and the corrections never make a corner jump.
/// </summary>
public sealed class TesseractLayoutTests
{
    public static TheoryData<double, double> Boxes()
    {
        var data = new TheoryData<double, double>();
        foreach (double size in (double[])[16, 20, 24, 32])
        {
            foreach (double scale in (double[])[1, 1.25, 1.5, 1.75])
            {
                data.Add(size, scale);
            }
        }

        return data;
    }

    [Fact]
    public void Every_line_has_one_weight_1_px_up_to_a_44_px_box()
    {
        Assert.Equal(1, TesseractLayout.Weight(16));
        Assert.Equal(1, TesseractLayout.Weight(44));
        Assert.Equal(2, TesseractLayout.Weight(88));
        Assert.Equal(1, TesseractLayout.DevicePixels(16, 1));
        Assert.Equal(1, TesseractLayout.DevicePixels(16, 1.25));
        Assert.Equal(2, TesseractLayout.DevicePixels(16, 1.5));
        Assert.Equal(2, TesseractLayout.DevicePixels(32, 2));
    }

    [Theory]
    [MemberData(nameof(Boxes))]
    public void At_rest_the_upright_edges_cover_whole_device_pixels_and_the_weight_is_whole_pixels(double size, double scale)
    {
        var figure = new TesseractFigure();
        var layout = new TesseractLayout();
        layout.Place(figure, size, scale);
        int pixels = TesseractLayout.DevicePixels(size, scale);

        Assert.Equal(pixels, layout.Thickness * scale, 9);
        int upright = 0;
        foreach (TesseractEdge edge in figure.Edges)
        {
            TesseractPoint a = layout.Points[edge.A];
            TesseractPoint b = layout.Points[edge.B];
            if (Math.Abs(figure.Corners[edge.A].U - figure.Corners[edge.B].U) < 1e-9)
            {
                upright++;
                Assert.Equal(a.X, b.X);

                // The line's left side lies on a pixel boundary.
                double left = (a.X * scale) - (pixels / 2.0);
                Assert.Equal(Math.Round(left), left, 9);
            }
        }

        Assert.True(upright >= 8, $"{upright} upright edges");
    }

    [Theory]
    [MemberData(nameof(Boxes))]
    public void Nothing_clips_and_no_corner_jumps_through_a_whole_loop(double size, double scale)
    {
        FakeTimeProvider time = TestClock.Create();
        var score = new TesseractScore(new SeededRandomSource(5), time);
        var figure = new TesseractFigure();
        var layout = new TesseractLayout();
        figure.Pose(score.Now());
        layout.Place(figure, size, scale);
        TesseractPoint[] before = layout.Points.ToArray();
        double reach = 0;
        for (int ms = 0; ms < 2 * 3_320; ms++)
        {
            time.Advance(TimeSpan.FromMilliseconds(1));
            figure.Pose(score.Now());
            layout.Place(figure, size, scale);
            for (int index = 0; index < 16; index++)
            {
                TesseractPoint point = layout.Points[index];
                Assert.InRange(point.X, 0, size);
                Assert.InRange(point.Y, 0, size);
                reach = Math.Max(reach, Math.Max(Math.Abs(point.X - (size / 2)), Math.Abs(point.Y - (size / 2))) / size);

                // A millisecond moves a corner a small part of a pixel: no snapping jump, at a beat's ends or anywhere. At a beat's end
                // the corners trade names (a quarter turn puts each where another was), so a point is matched to the nearest one before.
                double nearest = before.Min(earlier => Math.Max(Math.Abs(point.X - earlier.X), Math.Abs(point.Y - earlier.Y)));
                Assert.True(nearest < 0.25, $"corner {index} at {ms} ms moved {nearest:F3} px");
            }

            before = layout.Points.ToArray();
        }

        // Mid-move the figure reaches about 0.47 of the box from the centre, and never past 0.48; the spinner does not clip its
        // drawing, so a line's round end at the very edge is never cut.
        Assert.InRange(reach, 0.42, 0.48);
    }

    [Fact]
    public void Lines_that_share_a_corner_are_given_the_very_same_point()
    {
        var figure = new TesseractFigure();
        var layout = new TesseractLayout();
        figure.Pose(new TesseractPose(0, 1, 0.7));
        layout.Place(figure, 20, 1.25);
        var ends = new Dictionary<int, HashSet<TesseractPoint>>();
        foreach (TesseractEdge edge in figure.Edges)
        {
            foreach (int corner in (int[])[edge.A, edge.B])
            {
                if (!ends.TryGetValue(corner, out HashSet<TesseractPoint>? points))
                {
                    ends[corner] = points = [];
                }

                points.Add(layout.Points[corner]);
            }
        }

        Assert.Equal(16, ends.Count);
        Assert.All(ends.Values, static points => Assert.Single(points));
    }
}
