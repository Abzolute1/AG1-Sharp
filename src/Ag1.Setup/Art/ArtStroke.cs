using System.Numerics;

namespace Ag1.Setup.Art;

/// <summary>One line of the art: its points, in device-independent pixels of the panel, and how strong its ink is (0, the faintest, to 3).</summary>
internal sealed record ArtStroke(Vector2[] Points, int Tier);
