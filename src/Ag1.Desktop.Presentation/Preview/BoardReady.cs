namespace Ag1.Desktop.Presentation.Preview;

/// <summary>The board's page has started, for <paramref name="Folder"/>: it wants the theme and the frame to select.</summary>
/// <param name="Folder">The folder it shows, as its address names it.</param>
public sealed record BoardReady(string Folder) : BoardMessage;
