using System.Runtime.InteropServices;

namespace Ag1.Desktop.Presentation.Spinner;

/// <summary>A corner placed in the spinner's box, in device-independent pixels from its top left.</summary>
/// <param name="X">From the left edge.</param>
/// <param name="Y">From the top edge.</param>
[StructLayout(LayoutKind.Auto)]
public readonly record struct TesseractPoint(double X, double Y);
