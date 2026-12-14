using System.Runtime.InteropServices;

namespace Ag1.Desktop.Presentation.Text;

/// <summary>A piece of one line of code: where it starts, how long it is, and what it is.</summary>
/// <param name="Start">Its first character in the line.</param>
/// <param name="Length">How many characters it has.</param>
/// <param name="Kind">What it is.</param>
[StructLayout(LayoutKind.Auto)]
public readonly record struct CodeToken(int Start, int Length, CodeTokenKind Kind);
