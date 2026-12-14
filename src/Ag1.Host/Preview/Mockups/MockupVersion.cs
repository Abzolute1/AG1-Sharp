namespace Ag1.Host.Preview.Mockups;

/// <summary>One version of a mockup as the Host keeps it (2026-12-10).</summary>
/// <param name="Name">The mockup's name.</param>
/// <param name="Version">Its number, from 1.</param>
/// <param name="Title">Its title: the one given, else its document's, else its name.</param>
/// <param name="Width">The width it is drawn at, in CSS pixels.</param>
/// <param name="Height">The height it is drawn at first, in CSS pixels.</param>
/// <param name="Measured">Whether its height is measured from its content once drawn: a fragment that gave none.</param>
/// <param name="Kind">What its HTML is.</param>
internal sealed record MockupVersion(string Name, int Version, string Title, int Width, int Height, bool Measured, MockupKind Kind)
{
    /// <summary>How many versions its name has, as last read; its own number when just saved.</summary>
    public int Versions { get; init; } = Version;

    /// <summary>Every version's title up to this one, first to last, as kept with it; empty when it was kept without them.</summary>
    public IReadOnlyList<string> Titles { get; init; } = [];
}
