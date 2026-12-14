namespace Ag1.Desktop.Presentation.Preview;

/// <summary>
/// A mockup on the session's board called <c>sendPrompt</c> (2026-12-10): the board passed its text on from one of its own frames, and
/// the desktop puts it in the message box without sending it.
/// </summary>
/// <param name="File">The frame's file, the mockup's name with <c>.html</c>.</param>
/// <param name="Text">The words, at most <see cref="BoardMessages.MostPrompt"/> characters; written by the mockup, so untrusted.</param>
public sealed record BoardPrompt(string File, string Text) : BoardMessage;
