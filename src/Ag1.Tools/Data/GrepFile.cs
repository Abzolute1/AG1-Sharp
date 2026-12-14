namespace Ag1.Tools.Data;

/// <summary>A file with matching lines, as <c>grep</c> lists it when its output is <c>files</c> or <c>count</c>.</summary>
/// <param name="File">The file, relative to the workspace root.</param>
/// <param name="Count">How many of its lines match; 0 for the output <c>files</c>, whose search of a file ends at its first match.</param>
public sealed record GrepFile(string File, int Count);
