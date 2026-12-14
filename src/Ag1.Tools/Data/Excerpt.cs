namespace Ag1.Tools.Data;

/// <summary>One excerpt of a capsule as it was read.</summary>
/// <param name="Path">The path as asked.</param>
/// <param name="Status"><c>current</c>, <c>missing</c> (no such file) or <c>invalid</c> (not UTF-8 text, larger than 8 MiB, or the range starts after the file's end).</param>
/// <param name="File">The file as read, <c>file:&lt;path&gt;@sha256:&lt;hex&gt;</c>; null unless the file was read.</param>
/// <param name="Lines">The lines shown, <c>first-last</c>; null when none is.</param>
/// <param name="Text">The lines' text; empty when none is shown.</param>
/// <param name="Truncated">Whether the capsule's size cut this excerpt short or left it out.</param>
public sealed record Excerpt(string Path, string Status, string? File, string? Lines, string Text, bool Truncated);
