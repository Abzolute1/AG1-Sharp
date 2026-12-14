using System.Runtime.InteropServices;

namespace Ag1.Desktop.Presentation.Spinner;

/// <summary>An edge of the tesseract: the two corners it joins, by their index, and its shade, 0 the darkest and 1 the lightest.</summary>
/// <param name="A">The index of one corner, 0 to 15.</param>
/// <param name="B">The index of the other corner.</param>
/// <param name="Shade">The reference's <c>k</c>: lighter the deeper it lies along w and the more it faces us.</param>
[StructLayout(LayoutKind.Auto)]
public readonly record struct TesseractEdge(int A, int B, double Shade)
{
    /// <summary>
    /// The edge's ink, 0 for the darkest tone and 1 for the lightest: the reference's tone, <c>88 + k^1.3 · 167</c>, as a share of its range.
    /// The app maps 0 onto the tertiary text grey and 1 onto the primary text colour, so the figure follows the theme.
    /// </summary>
    public double Ink => Math.Pow(Shade, 1.3);
}
