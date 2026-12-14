namespace Ag1.Setup.Art;

/// <summary>The four candidates for the setup window's art, each drawn in fine lines from a seed.</summary>
internal enum ArtKind
{
    /// <summary>Terraces on the icon's three axes: a triangular lattice whose edges are drawn only where a smooth field steps up a level.</summary>
    Lattice,

    /// <summary>Contour lines of a smooth field, rising toward the lower right, every fifth a little stronger.</summary>
    Contours,

    /// <summary>Long streamlines through a slowly turning field, like threads drawn across the panel.</summary>
    Threads,

    /// <summary>Horizontal lines raised by a soft ridge, each hiding what lies behind it.</summary>
    Ridges,
}
