namespace Ag1.Domain.Preview;

/// <summary>What became of one call of the <c>mockup</c> tool: the version stored, the size it is drawn at, and the answer for the model.</summary>
/// <param name="Text">What the model is told: what was shown, whether it loaded and its script errors, what else is on the board.</param>
/// <param name="Version">The version stored, 1 for a new name.</param>
/// <param name="Width">The width of the frame, in CSS pixels.</param>
/// <param name="Height">The height of the frame as shown, in CSS pixels; measured for a fragment that gave none.</param>
/// <param name="Shown">Whether a desktop app showed it; false when none was open, and it is only stored.</param>
/// <param name="Blocked">The requests of the board the pane refused while it showed the mockup, which the journal records.</param>
public sealed record MockupShown(string Text, int Version, int Width, int Height, bool Shown, IReadOnlyList<PreviewBlocked> Blocked)
{
    /// <summary>Whether its height is measured from its content once drawn, so that <see cref="Height"/> is only where it starts.</summary>
    public bool Measured { get; init; }

    /// <summary>The title it is kept under: the one the call gave, else its document's, else its name; null when the Host gave none.</summary>
    public string? Title { get; init; }
}
