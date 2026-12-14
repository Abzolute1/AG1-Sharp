namespace Ag1.Tools.Data;

/// <summary>One matching line, or with <paramref name="IsContext"/> a line near one that <c>grep</c> shows as context.</summary>
/// <param name="File">The file, relative to the workspace root.</param>
/// <param name="Line">The line's number, counted from 1.</param>
/// <param name="Text">The line, cut to its first 400 bytes.</param>
/// <param name="IsContext">Whether the line is context rather than a match.</param>
public sealed record GrepMatch(string File, int Line, string Text, bool IsContext = false);
