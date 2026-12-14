namespace Ag1.Tools.Data;

/// <summary>One change a strength check made that its tests did not notice (2026-12-10): where, and the line before and after.</summary>
/// <param name="Path">The source file, relative to the workspace root, with <c>/</c> between its parts.</param>
/// <param name="Line">The line changed, counted from 1.</param>
/// <param name="Before">The line as the workspace has it, cut around the change when it is long.</param>
/// <param name="After">The same line with the change, cut the same way.</param>
public sealed record StrengthChangeData(string Path, int Line, string Before, string After);
