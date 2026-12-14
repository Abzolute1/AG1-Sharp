namespace Ag1.Tools.Text;

/// <summary>The lines a <see cref="LineWindow"/> kept, and what it saw of the rest.</summary>
/// <param name="Text">The kept lines, each behind its number.</param>
/// <param name="FirstLine">The number of the first kept line; 0 when none was kept.</param>
/// <param name="LineCount">How many lines were kept.</param>
/// <param name="TotalLines">How many lines the file has.</param>
/// <param name="Truncated">Whether a line was cut short or the kept lines end before the asked range does.</param>
/// <param name="NextOffset">The number of the first line after the kept ones, when the file has one.</param>
public sealed record LineWindowResult(string Text, int FirstLine, int LineCount, int TotalLines, bool Truncated, int? NextOffset);
