using System.Runtime.InteropServices;

namespace Ag1.Desktop.Presentation.Spinner;

/// <summary>A quarter turn's axis (0, 1 or 2 for x, y, z) and direction (1 or -1).</summary>
/// <param name="Axis">The cube's axis the figure turns about.</param>
/// <param name="Sign">The direction: 1 or -1.</param>
[StructLayout(LayoutKind.Auto)]
public readonly record struct TesseractTurn(int Axis, int Sign)
{
    /// <summary>Whether <paramref name="other"/> would undo this turn: the same axis, the other way.</summary>
    public bool Reverses(TesseractTurn other) => other.Axis == Axis && other.Sign != Sign;
}
