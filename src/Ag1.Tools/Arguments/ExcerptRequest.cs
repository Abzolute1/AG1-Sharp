namespace Ag1.Tools.Arguments;

/// <summary>One excerpt a capsule asks for.</summary>
/// <param name="Path">The file, relative to the workspace root.</param>
/// <param name="Start">The first line, counted from 1.</param>
/// <param name="End">The last line, at least <paramref name="Start"/>.</param>
public sealed record ExcerptRequest(string Path, int Start, int End);
