using System.Runtime.InteropServices;

namespace Ag1.Host.Preview.Board;

/// <summary>A frame's place and size on a board's surface, in the surface's pixels.</summary>
/// <param name="X">Its left edge.</param>
/// <param name="Y">Its top edge.</param>
/// <param name="Width">Its width.</param>
/// <param name="Height">Its height.</param>
[StructLayout(LayoutKind.Auto)]
internal readonly record struct BoardBox(double X, double Y, double Width, double Height)
{
    /// <summary>Its right edge.</summary>
    public double Right => X + Width;

    /// <summary>Its bottom edge.</summary>
    public double Bottom => Y + Height;

    /// <summary>Whether it and <paramref name="other"/> come nearer than <paramref name="gap"/> to each other, or overlap.</summary>
    public bool Crowds(BoardBox other, double gap) =>
        X < other.Right + gap && other.X < Right + gap && Y < other.Bottom + gap && other.Y < Bottom + gap;
}
