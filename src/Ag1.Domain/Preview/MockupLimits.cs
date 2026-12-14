namespace Ag1.Domain.Preview;

/// <summary>The bounds of the session's mockups (2026-12-10): what a name may be, how large a version may be, and how many are kept.</summary>
public static class MockupLimits
{
    /// <summary>The longest name.</summary>
    public const int LongestName = 40;

    /// <summary>The longest title.</summary>
    public const int LongestTitle = 120;

    /// <summary>The most bytes of one version, as UTF-8.</summary>
    public const int MostBytes = 1024 * 1024;

    /// <summary>The most versions kept of one name.</summary>
    public const int MostVersions = 30;

    /// <summary>The most names one session keeps.</summary>
    public const int MostNames = 100;

    /// <summary>The narrowest or lowest a mockup's frame may be asked to be.</summary>
    public const int SmallestSide = 120;

    /// <summary>The widest or tallest a mockup's frame may be asked to be.</summary>
    public const int LargestSide = 8_000;

    /// <summary>Whether <paramref name="name"/> is a mockup's name: 1 to 40 characters of a-z, 0-9 and the hyphen.</summary>
    public static bool IsName(string? name) =>
        name is { Length: > 0 and <= LongestName } && name.All(static c => c is (>= 'a' and <= 'z') or (>= '0' and <= '9') or '-');

    /// <summary>Whether <paramref name="side"/> is a side a mockup's frame may be asked for.</summary>
    public static bool IsSide(int side) => side is >= SmallestSide and <= LargestSide;
}
