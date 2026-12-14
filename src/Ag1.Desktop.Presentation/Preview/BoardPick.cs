namespace Ag1.Desktop.Presentation.Preview;

/// <summary>
/// The owner pointed at a mockup with a click, or at the empty board (plan revision 184, row D-P8-107): the message box names the file, or
/// takes the board's file out again. Moving or resizing a frame says nothing.
/// </summary>
/// <param name="File">The mockup's file name; null for none.</param>
public sealed record BoardPick(string? File) : BoardMessage;
