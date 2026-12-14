using Ag1.Desktop.Presentation.Spinner;
using Ag1.Testing;

namespace Ag1.Desktop.Tests.Spinner;

/// <summary>
/// What a frame of the spinner costs in pure code: reading the score, posing the figure, placing it in a box and reading each line's ink.
/// It must be far under 0.1 ms, so that several spinners on screen cost nothing worth naming, and allocate nothing, so that a long turn
/// never feeds the collector. 2026-12-11: timed as the fastest of twenty batches of a thousand frames, not as one stretch of twenty
/// thousand: a batch takes some ten milliseconds, under a scheduler's slice, so the fastest is one the machine did not interrupt, and
/// shows what the code costs; a saturated machine made one stretch 0.0525 ms a frame. A slow frame is slow in every batch.
/// </summary>
public sealed class TesseractCostTests
{
    [Fact]
    public void A_frame_costs_far_under_a_tenth_of_a_millisecond_and_allocates_nothing()
    {
        var score = new TesseractScore(new SeededRandomSource(1), TimeProvider.System);
        var figure = new TesseractFigure();
        var layout = new TesseractLayout();
        double sink = 0;
        for (int index = 0; index < 2_000; index++)
        {
            sink += Frame(score, figure, layout);
        }

        const int Batches = 20, Frames = 1_000;
        long allocated = GC.GetAllocatedBytesForCurrentThread();
        double perFrame = double.MaxValue;
        for (int batch = 0; batch < Batches; batch++)
        {
            long started = TimeProvider.System.GetTimestamp();
            for (int index = 0; index < Frames; index++)
            {
                sink += Frame(score, figure, layout);
            }

            perFrame = Math.Min(perFrame, TimeProvider.System.GetElapsedTime(started).TotalMilliseconds / Frames);
        }

        Assert.Equal(allocated, GC.GetAllocatedBytesForCurrentThread());
        Assert.True(perFrame < 0.05, $"a frame took {perFrame:F4} ms");
        Assert.True(sink > 0);
    }

    private static double Frame(TesseractScore score, TesseractFigure figure, TesseractLayout layout)
    {
        figure.Pose(score.Now());
        layout.Place(figure, 16, 1.25);
        double sum = 0;
        foreach (TesseractEdge edge in figure.Edges)
        {
            TesseractPoint a = layout.Points[edge.A];
            TesseractPoint b = layout.Points[edge.B];
            sum += a.X + b.Y + edge.Ink;
        }

        return sum;
    }
}
