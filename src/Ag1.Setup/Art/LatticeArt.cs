using System.Numerics;

namespace Ag1.Setup.Art;

/// <summary>
/// Terraces on the icon's three axes. A triangular lattice whose edges run upright and at thirty degrees either way, as the
/// tesseract's do, is laid over a smooth field that rises toward the foot of the panel; an edge is drawn only where the field steps
/// from one level to the next across it, so the lines gather into faceted contours. Each axis has its own strength of ink, as each face
/// of the icon has its own shade, and the top of the panel is left almost empty.
/// </summary>
internal static class LatticeArt
{
    private const double Side = 14;
    private const int Levels = 7;

    public static ArtDrawing Draw(float width, float height, ulong seed, double phase)
    {
        var noise = new GradientNoise(seed);
        double hx = Side * 0.8660254037844386;
        double hy = Side * 0.5;
        int across = (int)Math.Ceiling(width / hx) + 2;
        int down = (int)Math.Ceiling(height / hy) + 2;
        var strokes = new List<ArtStroke>();

        Vector2 At(int u, int v) => new((float)((u + v) * hx), (float)((u - v) * hy));

        int Level(Vector2 a, Vector2 b, Vector2 c)
        {
            double x = (a.X + b.X + c.X) / 3;
            double y = (a.Y + b.Y + c.Y) / 3;
            double field = (0.55 * noise.Layered((x / 170) + (phase * 0.05), (y / 170) + 3.1, 3)) + (1.3 * y / height) + (0.2 * x / width);
            return (int)Math.Floor(field * Levels);
        }

        int Up(int u, int v) => Level(At(u, v), At(u + 1, v), At(u, v + 1));
        int Down(int u, int v) => Level(At(u + 1, v), At(u + 1, v + 1), At(u, v + 1));

        void Edge(Vector2 a, Vector2 b, int one, int other, int axisTier)
        {
            if (one == other)
            {
                return;
            }

            Vector2 middle = (a + b) / 2;
            if (Math.Min(a.X, b.X) < 0 || Math.Max(a.X, b.X) > width || Math.Min(a.Y, b.Y) < height * 0.1f || Math.Max(a.Y, b.Y) > height)
            {
                return;
            }

            int tier = axisTier + (Math.Min(one, other) % 3 == 0 ? 1 : 0);
            if (middle.Y < height * 0.3f)
            {
                tier--;
            }

            if (tier >= 0)
            {
                strokes.Add(new ArtStroke([a, b], Math.Min(tier, ArtDrawing.Tiers - 1)));
            }
        }

        for (int u = -2; u <= across + down; u++)
        {
            for (int v = -down - 2; v <= across + 2; v++)
            {
                Vector2 a = At(u, v);
                if (a.X < -Side || a.X > width + Side || a.Y < -Side || a.Y > height + Side)
                {
                    continue;
                }

                int up = Up(u, v);
                Edge(a, At(u + 1, v), up, Down(u, v - 1), 2);
                Edge(a, At(u, v + 1), up, Down(u - 1, v), 0);
                Edge(At(u + 1, v), At(u, v + 1), up, Down(u, v), 1);
            }
        }

        return new ArtDrawing(ArtKind.Lattice, width, height, strokes);
    }
}
