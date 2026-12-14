namespace Ag1.Desktop.Presentation.Preview;

/// <summary>The owner asked to open the mockup alone, at full size.</summary>
/// <param name="File">The mockup's file name.</param>
public sealed record BoardOpen(string File) : BoardMessage;
