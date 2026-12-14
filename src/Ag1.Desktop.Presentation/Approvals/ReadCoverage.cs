namespace Ag1.Desktop.Presentation.Approvals;

/// <summary>
/// What of a scrolled request has been inside the viewport (§7.10 rule 1; plan revision 83, C28): the union of the content
/// intervals the viewport has shown, in the viewer's own coordinates. A field counts as displayed only when every part of it,
/// from its top to its bottom, lies in that union; a jump past part of it leaves that part unread.
/// </summary>
public sealed class ReadCoverage
{
    /// <summary>How far an edge may fall short of a shown interval and still count as shown, for rounding in layout.</summary>
    public const double Slack = 0.5;

    private readonly List<(double Top, double Bottom)> _shown = [];

    /// <summary>Takes in one view of the viewport: from <paramref name="top"/> to <paramref name="bottom"/> of the content.</summary>
    public void Show(double top, double bottom)
    {
        if (!(bottom > top) || double.IsNaN(top) || double.IsInfinity(bottom))
        {
            return;
        }

        _shown.Add((top, bottom));
        _shown.Sort(static (left, right) => left.Top.CompareTo(right.Top));
        var merged = new List<(double Top, double Bottom)>(_shown.Count);
        foreach ((double Top, double Bottom) next in _shown)
        {
            if (merged.Count > 0 && next.Top <= merged[^1].Bottom + Slack)
            {
                merged[^1] = (merged[^1].Top, Math.Max(merged[^1].Bottom, next.Bottom));
            }
            else
            {
                merged.Add(next);
            }
        }

        _shown.Clear();
        _shown.AddRange(merged);
    }

    /// <summary>Whether the content from <paramref name="top"/> to <paramref name="bottom"/> has all been shown.</summary>
    public bool Covers(double top, double bottom) =>
        _shown.Exists(shown => shown.Top <= top + Slack && shown.Bottom >= bottom - Slack);
}
