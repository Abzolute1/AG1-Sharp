using System.Globalization;

namespace Ag1.Kernel.Review;

/// <summary>
/// Where a quote of a verdict stands, as the reviewer wrote it (2026-12-10): <c>goal</c>, the goal's own text; <c>command</c>, the output
/// of a command the reviewer ran in its review; or <c>path:line</c>, a file of the workspace at a line, also written
/// <c>path:first-last</c> for a quote over several lines.
/// </summary>
/// <param name="Kind">Which of the three, or none that was understood.</param>
/// <param name="Path">The file, compared as <see cref="QuoteText.Path"/> makes it; null unless a file.</param>
/// <param name="First">The line, from 1; 0 unless a file.</param>
/// <param name="Last">The last line the reviewer named; <paramref name="First"/> when it named one.</param>
internal sealed record ReviewPlace(ReviewPlaceKind Kind, string? Path = null, int First = 0, int Last = 0)
{
    /// <summary>The place <paramref name="written"/> names.</summary>
    public static ReviewPlace Of(string written)
    {
        ArgumentNullException.ThrowIfNull(written);
        string place = written.Trim().Trim('`');
        if (string.Equals(place, "goal", StringComparison.OrdinalIgnoreCase))
        {
            return new ReviewPlace(ReviewPlaceKind.Goal);
        }

        if (string.Equals(place, "command", StringComparison.OrdinalIgnoreCase))
        {
            return new ReviewPlace(ReviewPlaceKind.Command);
        }

        int colon = place.LastIndexOf(':');
        if (colon <= 0)
        {
            return new ReviewPlace(ReviewPlaceKind.Unknown);
        }

        string path = QuoteText.Path(place[..colon]);
        string[] lines = place[(colon + 1)..].Split('-');
        return path.Length > 0
            && lines.Length is 1 or 2
            && int.TryParse(lines[0], NumberStyles.None, CultureInfo.InvariantCulture, out int first) && first > 0
            && (lines.Length == 1 ? first : int.TryParse(lines[1], NumberStyles.None, CultureInfo.InvariantCulture, out int named) ? named : -1) is var last
            && last >= first
                ? new ReviewPlace(ReviewPlaceKind.File, path, first, last)
                : new ReviewPlace(ReviewPlaceKind.Unknown);
    }
}
