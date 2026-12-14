namespace Ag1.Desktop.Presentation.Preview;

/// <summary>
/// Which of the strip's tabs are drawn in the header and which wait behind its one "more" button (2026-12-13): the strip never wraps and
/// never pushes the header's buttons out. All are drawn when all fit; otherwise the shown tab is always drawn, the others from the left as
/// long as they fit beside it and the button, and the rest, in their order, go in the button's list.
/// </summary>
public static class PreviewTabFit
{
    /// <summary>
    /// The tabs drawn and the tabs listed, by index, each in the strip's order: <paramref name="widths"/> are the tabs' own widths,
    /// <paramref name="room"/> the strip's, <paramref name="more"/> the button's, and <paramref name="current"/> the shown tab's index, or -1.
    /// </summary>
    public static (IReadOnlyList<int> Drawn, IReadOnlyList<int> Listed) Split(IReadOnlyList<double> widths, double room, double more, int current)
    {
        ArgumentNullException.ThrowIfNull(widths);
        if (widths.Sum() <= room)
        {
            return ([.. Enumerable.Range(0, widths.Count)], []);
        }

        double left = room - more - (current >= 0 && current < widths.Count ? widths[current] : 0);
        var drawn = new SortedSet<int>();
        if (current >= 0 && current < widths.Count)
        {
            _ = drawn.Add(current);
        }

        for (int index = 0; index < widths.Count; index++)
        {
            if (index == current)
            {
                continue;
            }

            if (widths[index] > left)
            {
                break;
            }

            left -= widths[index];
            _ = drawn.Add(index);
        }

        return ([.. drawn], [.. Enumerable.Range(0, widths.Count).Where(index => !drawn.Contains(index))]);
    }
}
