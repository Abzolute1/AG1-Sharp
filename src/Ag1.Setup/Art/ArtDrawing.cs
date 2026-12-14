using System.Numerics;

namespace Ag1.Setup.Art;

/// <summary>
/// One drawing of the art: lines only, in four strengths of one ink, for a panel of <see cref="Width"/> by <see cref="Height"/>
/// device-independent pixels. The window draws each strength as one path of hairlines a device pixel wide, so it is sharp at any scale;
/// the colours are the theme's.
/// </summary>
internal sealed record ArtDrawing(ArtKind Kind, float Width, float Height, IReadOnlyList<ArtStroke> Strokes)
{
    /// <summary>How many strengths of ink there are.</summary>
    public const int Tiers = 4;

    /// <summary>The seed every candidate is drawn from: the same picture every time.</summary>
    public const ulong Seed = 0xA61_5E7_0001UL;

    /// <summary>Draws <paramref name="kind"/> for a panel of the given size; <paramref name="phase"/> moves it, very slowly, through its field.</summary>
    public static ArtDrawing Draw(ArtKind kind, float width, float height, ulong seed = Seed, double phase = 0) => kind switch
    {
        ArtKind.Lattice => LatticeArt.Draw(width, height, seed, phase),
        ArtKind.Contours => ContourArt.Draw(width, height, seed, phase),
        ArtKind.Threads => ThreadArt.Draw(width, height, seed, phase),
        _ => RidgeArt.Draw(width, height, seed, phase),
    };

    /// <summary>The strokes of one strength.</summary>
    public IEnumerable<ArtStroke> OfTier(int tier) => Strokes.Where(stroke => stroke.Tier == tier);

    /// <summary>Whether every point lies within the panel, with a margin of <paramref name="margin"/>.</summary>
    public bool Within(float margin) => Strokes.All(stroke => stroke.Points.All(point => point.X >= -margin && point.Y >= -margin && point.X <= Width + margin && point.Y <= Height + margin));

    /// <summary>A short digest of every point, to show the same seed draws the same picture.</summary>
    public ulong Digest()
    {
        ulong hash = 14695981039346656037UL;
        foreach (ArtStroke stroke in Strokes)
        {
            hash = (hash ^ (ulong)stroke.Tier) * 1099511628211UL;
            foreach (Vector2 point in stroke.Points)
            {
                hash = (hash ^ (ulong)BitConverter.SingleToInt32Bits(point.X)) * 1099511628211UL;
                hash = (hash ^ (ulong)BitConverter.SingleToInt32Bits(point.Y)) * 1099511628211UL;
            }
        }

        return hash;
    }
}
