namespace Ag1.Desktop.Presentation.Text;

/// <summary>
/// Where each run of a drawing's text is drawn over the picture (images of 2026-12-04, D-P8-82). The view sets each run in a text
/// block at <see cref="FontSize"/>, measures its width and the distance from its top to its baseline, and gets here the transform
/// that takes the block from its own pixels to the drawing's box: lines anchored as <c>text-anchor</c> says by their whole width,
/// each baseline where <c>dominant-baseline</c> puts it, every transform around the text and the drawing's viewBox applied.
/// A text block is set in pixels near the size it is shown at and scaled only by what is left, so text in a drawing of tiny or huge
/// units is drawn as crisply as any other.
/// </summary>
public static class SvgTextLayout
{
    /// <summary>The smallest font size a run is set in, in pixels.</summary>
    public const double SmallestFont = 1;

    /// <summary>The largest font size a run is set in, in pixels.</summary>
    public const double LargestFont = 1_000;

    /// <summary>The scale from <paramref name="text"/>'s units to the drawing's box: what its font sizes are multiplied by.</summary>
    public static double Scale(SvgText text, SvgMatrix view)
    {
        ArgumentNullException.ThrowIfNull(text);
        SvgMatrix total = text.Transform.Then(view);
        return total.IsFinite && total.Scale is > 1e-9 and < 1e9 ? total.Scale : 0;
    }

    /// <summary>The font size, in pixels, to set <paramref name="run"/> in, its text being shown at <paramref name="scale"/>.</summary>
    public static double FontSize(SvgTextRun run, double scale)
    {
        ArgumentNullException.ThrowIfNull(run);
        return Math.Clamp(run.FontSize * scale, SmallestFont, LargestFont);
    }

    /// <summary>
    /// How far below the y position a run's alphabetic baseline is, in ems, for the line that sits on it: the values a browser gives
    /// Arial, the font models most often name.
    /// </summary>
    public static double Shift(SvgTextBaseline baseline) => baseline switch
    {
        SvgTextBaseline.Middle => 0.26,
        SvgTextBaseline.Central => 0.35,
        SvgTextBaseline.Hanging => 0.72,
        SvgTextBaseline.TextTop => 0.9,
        SvgTextBaseline.TextBottom => -0.21,
        _ => 0,
    };

    /// <summary>
    /// The transform of each run of <paramref name="text"/>, in order, from its text block's pixels to the drawing's box, given each
    /// block's <paramref name="measured"/> width and distance from its top to its baseline in pixels; empty when the text is shown
    /// at no size.
    /// </summary>
    public static IReadOnlyList<SvgMatrix> Place(SvgText text, SvgMatrix view, IReadOnlyList<(double Width, double Baseline)> measured)
    {
        ArgumentNullException.ThrowIfNull(text);
        ArgumentNullException.ThrowIfNull(measured);
        if (measured.Count != text.Runs.Count())
        {
            throw new ArgumentException("There must be one measure for each run.", nameof(measured));
        }

        double scale = Scale(text, view);
        if (scale == 0)
        {
            return [];
        }

        SvgMatrix total = text.Transform.Then(view);
        SvgMatrix unscaled = SvgMatrix.Scaling(1 / scale, 1 / scale);
        var placed = new List<SvgMatrix>(measured.Count);
        (double penX, double penY) = (0, 0);
        int index = 0;
        foreach (SvgTextChunk chunk in text.Chunks)
        {
            double x = chunk.X ?? penX;
            double y = chunk.Y ?? penY;
            double? start = null;
            var origins = new List<(double X, double Y)>(chunk.Runs.Count);
            for (int at = 0; at < chunk.Runs.Count; at++)
            {
                x += chunk.Runs[at].Dx;
                y += chunk.Runs[at].Dy;
                start ??= x;
                origins.Add((x, y));
                x += measured[index + at].Width / scale;
            }

            double width = x - (start ?? x);
            double anchor = chunk.Anchor switch
            {
                SvgTextAnchor.Middle => -width / 2,
                SvgTextAnchor.End => -width,
                _ => 0,
            };
            for (int at = 0; at < chunk.Runs.Count; at++)
            {
                SvgTextRun run = chunk.Runs[at];
                double em = FontSize(run, scale) / scale;
                double top = origins[at].Y + (Shift(run.Baseline) * em) - (measured[index + at].Baseline / scale);
                placed.Add(unscaled.Then(SvgMatrix.Translate(origins[at].X + anchor, top)).Then(total));
            }

            (penX, penY) = (x + anchor, y);
            index += chunk.Runs.Count;
        }

        return placed;
    }
}
