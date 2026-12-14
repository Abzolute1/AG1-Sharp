namespace Ag1.Desktop.Presentation.Preview;

/// <summary>One frame as the board shows it.</summary>
/// <param name="File">The mockup's file name.</param>
/// <param name="X">Its left edge on the surface.</param>
/// <param name="Y">Its top edge on the surface.</param>
/// <param name="Width">Its width as drawn.</param>
/// <param name="Height">Its height as drawn.</param>
/// <param name="Sized">Whether the owner gave it that size by its edges.</param>
/// <param name="Title">The mockup's title, which the Host read from its file; untrusted text.</param>
/// <param name="Loaded">Whether its document has loaded.</param>
public sealed record BoardFrameState(string File, double X, double Y, double Width, double Height, bool Sized, string Title, bool Loaded)
{
    /// <summary>On the session's board of mockups (2026-12-10): the version the frame shows; null on a folder's board.</summary>
    public int? Version { get; init; }

    /// <summary>On the session's board of mockups: how many versions the mockup has; 0 on a folder's board.</summary>
    public int Versions { get; init; }
}
