namespace Ag1.Desktop.Presentation.Text;

/// <summary>A fence still open at the end of a text: how it closes, and its code's lines so far, the last one perhaps unfinished.</summary>
/// <param name="Mark">Its character, a backtick or a tilde.</param>
/// <param name="Length">How many of them opened it.</param>
/// <param name="Indent">Its indent, taken off each of its lines.</param>
/// <param name="Language">The language it names.</param>
/// <param name="Depth">How deep in lists it is.</param>
/// <param name="Lines">Its lines so far.</param>
internal sealed record OpenFence(char Mark, int Length, int Indent, string Language, int Depth, IReadOnlyList<string> Lines);
