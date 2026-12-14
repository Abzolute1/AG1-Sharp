namespace Ag1.Tools.Data;

/// <summary>The size of a site icon as the tool host sends it.</summary>
public static class WebIcon
{
    /// <summary>The width and the height, in pixels.</summary>
    public const int Size = 32;

    /// <summary>The bytes of one icon: four for each pixel.</summary>
    public const int Bytes = Size * Size * 4;
}
