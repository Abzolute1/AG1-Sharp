using System.Runtime.InteropServices;

namespace Ag1.ToolHost.Strength;

/// <summary>One replacement of text: <paramref name="Length"/> characters at <paramref name="Start"/> become <paramref name="Replacement"/>.</summary>
/// <param name="Start">Where the replaced text starts.</param>
/// <param name="Length">How many characters are replaced; 0 inserts.</param>
/// <param name="Replacement">What takes their place.</param>
[StructLayout(LayoutKind.Auto)]
internal readonly record struct TextEdit(int Start, int Length, string Replacement);
