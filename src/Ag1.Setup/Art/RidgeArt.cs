using System.Numerics;

namespace Ag1.Setup.Art;

/// <summary>
/// Ridges: horizontal lines, closer together toward the back, each raised by a soft ridge a little right of centre and roughened by noise.
/// Each line hides the parts of the ones behind it that it rises in front of, so they read as one quiet surface; the back lines are the
/// faintest, and the top of the panel is sky.
/// </summary>
internal static class RidgeArt
{
    private const int Lines = 36;
    private const float Step = 2;

    public static ArtDrawing Draw(float width, float height, ulong seed, double phase)
    {
        var noise = new GradientNoise(seed ^ 0x2D);
        int samples = (int)Math.Ceiling(width / Step) + 1;
        float[] horizon = new float[samples];
        Array.Fill(horizon, float.MaxValue);
        var strokes = new List<ArtStroke>();
        for (int line = Lines - 1; line >= 0; line--)
        {
            double depth = (double)line / (Lines - 1);
            double baseY = height * (0.4 + (0.56 * Math.Pow(depth, 1.3)));
            double lift = height * 0.16 * (0.3 + (0.7 * depth));
            int tier = (line < Lines / 3 ? 0 : line < Lines * 2 / 3 ? 1 : 2) + (line % 6 == 5 ? 1 : 0);
            var run = new List<Vector2>();
            for (int sample = 0; sample < samples; sample++)
            {
                double x = sample * Step;
                double across = (x - (width * 0.6)) / (width * 0.3);
                double ridge = Math.Exp(-across * across);
                double rough = 0.55 + (0.45 * noise.Layered((x / 70) + (line * 0.31) + (phase * 0.05), line * 0.17, 3));
                double y = baseY - (lift * ridge * rough) - (3 * noise.At(x / 26, (line * 0.9) + 40));
                var point = new Vector2((float)x, (float)y);
                if (point.Y < horizon[sample] - 0.75f)
                {
                    run.Add(point);
                    horizon[sample] = point.Y;
                }
                else
                {
                    Flush(run, tier, strokes);
                }
            }

            Flush(run, tier, strokes);
        }

        return new ArtDrawing(ArtKind.Ridges, width, height, strokes);
    }

    private static void Flush(List<Vector2> run, int tier, List<ArtStroke> strokes)
    {
        if (run.Count > 1)
        {
            strokes.Add(new ArtStroke([.. run], tier));
        }

        run.Clear();
    }
}
