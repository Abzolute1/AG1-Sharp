namespace Ag1.Tools.Text;

/// <summary>A place in a file that equals the text an edit looked for once whitespace is ignored.</summary>
/// <param name="Line">The number of its first line, from 1.</param>
/// <param name="Text">The file's own text there, as the edit would have to give it.</param>
public sealed record EditCandidate(int Line, string Text);
