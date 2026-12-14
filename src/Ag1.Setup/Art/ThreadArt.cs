using System.Numerics;

namespace Ag1.Setup.Art;

/// <summary>
/// Threads: long streamlines followed from the left edge through a field whose direction turns slowly across the panel, rising a little
/// toward the right. They start in the lower two thirds, so they gather and part there and leave the top open; most are faint, a few
/// stronger, as a handful of threads catch the light.
/// </summary>
internal static class ThreadArt
{
    private const int Count = 64;
    private const float Step = 2;

    public static ArtDrawing Draw(float width, float height, ulong seed, double phase)
    {
        var noise = new GradientNoise(seed ^ 0x7E);
        var random = new SeededRandom(seed ^ 0x7E7E);
        var strokes = new List<ArtStroke>();
        for (int thread = 0; thread < Count; thread++)
        {
            double y = height * (0.34 + (0.74 * (thread + random.NextDouble()) / Count));
            double x = 0;
            var points = new List<Vector2>();
            for (int step = 0; step < 600; step++)
            {
                points.Add(new Vector2((float)x, (float)y));
                double angle = -0.32 + (1.25 * noise.Layered((x / 230) + (phase * 0.05), y / 230, 2));
                x += Step * Math.Cos(angle);
                y += Step * Math.Sin(angle);
                if (x < 0 || x > width || y < 0 || y > height)
                {
                    break;
                }
            }

            double draw = random.NextDouble();
            int tier = draw < 0.5 ? 0 : draw < 0.82 ? 1 : draw < 0.96 ? 2 : 3;
            if (points.Count > 1)
            {
                strokes.Add(new ArtStroke([.. points], tier));
            }
        }

        return new ArtDrawing(ArtKind.Threads, width, height, strokes);
    }
}
