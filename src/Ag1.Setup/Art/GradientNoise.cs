namespace Ag1.Setup.Art;

/// <summary>Smooth two-dimensional gradient noise (Perlin's, improved), its lattice shuffled by a seed; values lie roughly in [-1, 1].</summary>
internal sealed class GradientNoise
{
    private readonly int[] _lattice = new int[512];

    public GradientNoise(ulong seed)
    {
        var random = new SeededRandom(seed);
        int[] order = [.. Enumerable.Range(0, 256)];
        for (int index = order.Length - 1; index > 0; index--)
        {
            int other = random.Below(index + 1);
            (order[index], order[other]) = (order[other], order[index]);
        }

        for (int index = 0; index < _lattice.Length; index++)
        {
            _lattice[index] = order[index & 255];
        }
    }

    /// <summary>The noise at (<paramref name="x"/>, <paramref name="y"/>).</summary>
    public double At(double x, double y)
    {
        double floorX = Math.Floor(x);
        double floorY = Math.Floor(y);
        int cellX = (int)floorX & 255;
        int cellY = (int)floorY & 255;
        double fx = x - floorX;
        double fy = y - floorY;
        double u = Fade(fx);
        double v = Fade(fy);
        int a = _lattice[cellX] + cellY;
        int b = _lattice[cellX + 1] + cellY;
        double bottom = Lerp(u, Gradient(_lattice[a], fx, fy), Gradient(_lattice[b], fx - 1, fy));
        double top = Lerp(u, Gradient(_lattice[a + 1], fx, fy - 1), Gradient(_lattice[b + 1], fx - 1, fy - 1));
        return Lerp(v, bottom, top);
    }

    /// <summary>Several octaves of the noise added, each half as strong and twice as fine as the one before.</summary>
    public double Layered(double x, double y, int octaves)
    {
        double sum = 0;
        double strength = 1;
        double scale = 1;
        double total = 0;
        for (int octave = 0; octave < octaves; octave++)
        {
            sum += strength * At(x * scale, y * scale);
            total += strength;
            strength *= 0.5;
            scale *= 2.03;
        }

        return sum / total;
    }

    private static double Fade(double t) => t * t * t * ((t * ((t * 6) - 15)) + 10);

    private static double Lerp(double t, double a, double b) => a + (t * (b - a));

    private static double Gradient(int hash, double x, double y) => (hash & 7) switch
    {
        0 => x + y,
        1 => -x + y,
        2 => x - y,
        3 => -x - y,
        4 => x,
        5 => -x,
        6 => y,
        _ => -y,
    };
}
