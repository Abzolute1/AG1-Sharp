using System.Runtime.InteropServices;

namespace Ag1.Tools.Text;

/// <summary>One line of a line diff: kept (<c>' '</c>), removed (<c>'-'</c>) or added (<c>'+'</c>).</summary>
/// <param name="Kind">Which of the three.</param>
/// <param name="Before">The line's index in the old text; -1 for an added line.</param>
/// <param name="After">The line's index in the new text; -1 for a removed line.</param>
[StructLayout(LayoutKind.Auto)]
internal readonly record struct DiffLine(char Kind, int Before, int After);
