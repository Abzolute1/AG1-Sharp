namespace Ag1.Desktop.Presentation.Conversation;

/// <summary>
/// One line of what a step gave, as its opened row shows it: a line of a command's output, a search's hit with its file and line, a
/// line read with its number. The text is the tool's, shown as text and never acted on.
/// </summary>
/// <param name="Place">Where it is, in the quiet column: <c>src/Parser.cs:42</c> for a hit, <c>12</c> for a line read; empty for output.</param>
/// <param name="Text">The line itself.</param>
public sealed record WorkResultLine(string Place, string Text);
