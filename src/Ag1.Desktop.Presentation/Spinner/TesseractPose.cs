using System.Runtime.InteropServices;

namespace Ag1.Desktop.Presentation.Spinner;

/// <summary>
/// Where the tesseract is in its score: how far it has folded in the plane of z and w, and how far it has turned about one of the
/// cube's axes (none when <paramref name="Axis"/> is -1). The rest pose, the app icon's, is all zeros.
/// </summary>
/// <param name="Fold">The fold, in radians: 0 at rest, a quarter turn at the end of the fold.</param>
/// <param name="Axis">The axis of the turn, 0, 1 or 2; -1 when the figure is not turning.</param>
/// <param name="Angle">The turn, in radians, signed by its direction.</param>
[StructLayout(LayoutKind.Auto)]
public readonly record struct TesseractPose(double Fold, int Axis, double Angle)
{
    /// <summary>A quarter turn, in radians.</summary>
    public const double Quarter = Math.PI / 2;

    /// <summary>The rest pose: the app icon's.</summary>
    public static TesseractPose Rest => new(0, -1, 0);

    /// <summary>How far through its move the pose is, 0 at the start and 1 at the end; 0 for the rest pose.</summary>
    public double Progress => Axis >= 0 ? Math.Abs(Angle) / Quarter : Fold / Quarter;

    /// <summary>Where this move ends: a full quarter of the same turn or of the fold, which lands on the rest pose again.</summary>
    public TesseractPose End => Axis >= 0 ? new TesseractPose(0, Axis, Math.Sign(Angle) * Quarter) : Fold > 0 ? new TesseractPose(Quarter, -1, 0) : Rest;
}
