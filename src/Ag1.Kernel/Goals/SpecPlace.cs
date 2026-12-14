using System.Globalization;

namespace Ag1.Kernel.Goals;

/// <summary>Where a specification says something: a file and a range of its lines, written <c>FILE:first-last</c> or <c>FILE:line</c>.</summary>
/// <param name="Path">The file, relative to the workspace root.</param>
/// <param name="First">The first line, from 1.</param>
/// <param name="Last">The last line, at least <paramref name="First"/>.</param>
internal sealed record SpecPlace(string Path, int First, int Last)
{
    /// <summary>The place <paramref name="text"/> names; null when it is not of either form.</summary>
    public static SpecPlace? Parse(string text)
    {
        ArgumentNullException.ThrowIfNull(text);
        int colon = text.LastIndexOf(':');
        if (colon <= 0 || colon == text.Length - 1)
        {
            return null;
        }

        string path = text[..colon].Trim();
        string lines = text[(colon + 1)..].Trim();
        int dash = lines.IndexOf('-', StringComparison.Ordinal);
        string first = dash < 0 ? lines : lines[..dash].Trim();
        string last = dash < 0 ? lines : lines[(dash + 1)..].Trim();
        return path.Length > 0
            && int.TryParse(first, NumberStyles.None, CultureInfo.InvariantCulture, out int from)
            && int.TryParse(last, NumberStyles.None, CultureInfo.InvariantCulture, out int to)
            && from >= 1 && to >= from
            ? new SpecPlace(path.Replace('\\', '/'), from, to)
            : null;
    }

    /// <inheritdoc />
    public override string ToString() => First == Last
        ? string.Create(CultureInfo.InvariantCulture, $"{Path}:{First}")
        : string.Create(CultureInfo.InvariantCulture, $"{Path}:{First}-{Last}");
}
