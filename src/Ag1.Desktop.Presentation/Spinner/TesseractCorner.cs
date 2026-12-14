using System.Runtime.InteropServices;

namespace Ag1.Desktop.Presentation.Spinner;

/// <summary>A corner of the tesseract as seen: its place on screen in the figure's units, its depth along w, and how much it faces us.</summary>
/// <param name="U">Across the screen, right positive.</param>
/// <param name="V">Down the screen, down positive.</param>
/// <param name="W">Its fourth coordinate after the fold: -1 is the far cell, drawn smallest and inside.</param>
/// <param name="Toward">How far it lies toward the viewer at (1, 1, 1), from -√3 to √3.</param>
[StructLayout(LayoutKind.Auto)]
public readonly record struct TesseractCorner(double U, double V, double W, double Toward);
