using System.Numerics;

namespace Ag1.Setup.Art;

/// <summary>
/// Contour lines of a smooth field: a broad rise toward the lower right, shaped by noise, traced by marching squares on a 4 px grid at
/// evenly spaced levels. Every fifth level is a little stronger and every tenth stronger again, as on a survey map, and the lines thin out toward the top.
/// </summary>
internal static class ContourArt
{
    private const float Grid = 4;
    private const int Levels = 26;

    public static ArtDrawing Draw(float width, float height, ulong seed, double phase)
    {
        var noise = new GradientNoise(seed ^ 0xC0);
        int columns = (int)Math.Ceiling(width / Grid) + 1;
        int rows = (int)Math.Ceiling(height / Grid) + 1;
        double[][] field = [.. Enumerable.Range(0, columns).Select(_ => new double[rows])];
        double low = double.MaxValue;
        double high = double.MinValue;
        double cx = width * 0.82;
        double cy = height * 0.8;
        double spread = width * 0.5;
        for (int i = 0; i < columns; i++)
        {
            for (int j = 0; j < rows; j++)
            {
                double x = i * Grid;
                double y = j * Grid;
                double distance = ((x - cx) * (x - cx)) + ((y - cy) * (y - cy));
                double value = (0.7 * noise.Layered((x / 160) + (phase * 0.04), y / 160, 3)) + (1.2 * Math.Exp(-distance / (2 * spread * spread)));
                field[i][j] = value;
                low = Math.Min(low, value);
                high = Math.Max(high, value);
            }
        }

        var strokes = new List<ArtStroke>();
        for (int level = 1; level < Levels; level++)
        {
            double threshold = low + ((high - low) * level / Levels);
            int baseTier = level % 10 == 0 ? 3 : level % 5 == 0 ? 2 : 1;
            for (int i = 0; i < columns - 1; i++)
            {
                for (int j = 0; j < rows - 1; j++)
                {
                    Trace(field, i, j, threshold, (a, b) =>
                    {
                        float middle = (a.Y + b.Y) / 2;
                        if (middle < height * 0.08f || Math.Max(a.X, b.X) > width || Math.Max(a.Y, b.Y) > height)
                        {
                            return;
                        }

                        int tier = baseTier - (middle < height * 0.32f ? 1 : 0);
                        strokes.Add(new ArtStroke([a, b], tier));
                    });
                }
            }
        }

        return new ArtDrawing(ArtKind.Contours, width, height, strokes);
    }

    /// <summary>The segments where one cell crosses <paramref name="threshold"/>, by marching squares; a saddle is split the same way every time.</summary>
    private static void Trace(double[][] field, int i, int j, double threshold, Action<Vector2, Vector2> segment)
    {
        double a = field[i][j];
        double b = field[i + 1][j];
        double c = field[i + 1][j + 1];
        double d = field[i][j + 1];
        int index = (a > threshold ? 1 : 0) | (b > threshold ? 2 : 0) | (c > threshold ? 4 : 0) | (d > threshold ? 8 : 0);
        if (index is 0 or 15)
        {
            return;
        }

        float x = i * Grid;
        float y = j * Grid;
        Vector2 Top() => new(x + (Grid * Cross(a, b, threshold)), y);
        Vector2 Right() => new(x + Grid, y + (Grid * Cross(b, c, threshold)));
        Vector2 Bottom() => new(x + (Grid * Cross(d, c, threshold)), y + Grid);
        Vector2 Left() => new(x, y + (Grid * Cross(a, d, threshold)));
        switch (index)
        {
            case 1 or 14: segment(Left(), Top()); break;
            case 2 or 13: segment(Top(), Right()); break;
            case 3 or 12: segment(Left(), Right()); break;
            case 4 or 11: segment(Right(), Bottom()); break;
            case 6 or 9: segment(Top(), Bottom()); break;
            case 7 or 8: segment(Left(), Bottom()); break;
            case 5:
                segment(Left(), Top());
                segment(Right(), Bottom());
                break;
            default:
                segment(Top(), Right());
                segment(Left(), Bottom());
                break;
        }
    }

    private static float Cross(double from, double to, double threshold) => (float)Math.Clamp((threshold - from) / (to - from), 0, 1);
}
