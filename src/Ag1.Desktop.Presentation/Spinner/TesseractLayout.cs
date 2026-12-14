namespace Ag1.Desktop.Presentation.Spinner;

/// <summary>
/// Places a posed <see cref="TesseractFigure"/> in a square box of a given size, at a given number of device pixels per
/// device-independent pixel. Each corner is placed once, and every line that ends there is given that same point, so lines meet
/// exactly. All lines have one weight, the reference's <c>max(1, size / 44)</c>, rounded to whole device pixels so that it stays
/// sharp. At rest every corner's horizontal place is moved to the device pixel grid (the centre of a pixel for an odd weight, its
/// edge for an even one), so the upright edges, the only axis-aligned ones in the icon's pose, cover whole pixels; during a move
/// that correction slides from the start pose's to the end pose's, so nothing jumps. It allocates nothing after it is made.
/// </summary>
public sealed class TesseractLayout
{
    /// <summary>The figure's unit as a share of the box: the outer hexagon's corner is 3.2 units, 0.38 of the box, from the centre.</summary>
    public const double UnitOfBox = 0.118;

    private readonly TesseractPoint[] _points = new TesseractPoint[TesseractFigure.CornerCount];
    private readonly TesseractFigure _rest = new();
    private readonly TesseractFigure _end = new();

    /// <summary>Each corner's place in the box, by the figure's corner index.</summary>
    public ReadOnlySpan<TesseractPoint> Points => _points;

    /// <summary>Every line's weight, in device-independent pixels: a whole number of device pixels.</summary>
    public double Thickness { get; private set; } = 1;

    /// <summary>The reference's line weight for a box of <paramref name="size"/>: 1 px up to a 44 px box.</summary>
    public static double Weight(double size) => Math.Max(1, size / 44);

    /// <summary>The line weight in whole device pixels, at least one.</summary>
    public static int DevicePixels(double size, double scale) => Math.Max(1, (int)Math.Round(Weight(size) * scale, MidpointRounding.AwayFromZero));

    /// <summary>Places <paramref name="figure"/>'s corners in a box of <paramref name="size"/> at <paramref name="scale"/> device pixels per unit.</summary>
    public void Place(TesseractFigure figure, double size, double scale)
    {
        ArgumentNullException.ThrowIfNull(figure);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(size);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(scale);
        TesseractPose pose = figure.Current;
        double progress = Math.Clamp(pose.Progress, 0, 1);
        if (progress > 0)
        {
            _end.Pose(pose.End);
        }

        int pixels = DevicePixels(size, scale);
        Thickness = pixels / scale;
        double unit = size * UnitOfBox;
        double centre = size / 2;
        ReadOnlySpan<TesseractCorner> now = figure.Corners;
        ReadOnlySpan<TesseractCorner> rest = _rest.Corners;
        ReadOnlySpan<TesseractCorner> end = _end.Corners;
        for (int index = 0; index < _points.Length; index++)
        {
            double shift = Shift(centre + (rest[index].U * unit), scale, pixels);
            if (progress > 0)
            {
                shift = ((1 - progress) * shift) + (progress * Shift(centre + (end[index].U * unit), scale, pixels));
            }

            _points[index] = new TesseractPoint(centre + (now[index].U * unit) + shift, centre + (now[index].V * unit));
        }
    }

    /// <summary>How far <paramref name="x"/> moves to put a line of <paramref name="pixels"/> device pixels on whole pixels.</summary>
    public static double Shift(double x, double scale, int pixels)
    {
        double device = x * scale;
        double target = pixels % 2 == 1 ? Math.Floor(device) + 0.5 : Math.Round(device, MidpointRounding.AwayFromZero);
        return (target - device) / scale;
    }
}
