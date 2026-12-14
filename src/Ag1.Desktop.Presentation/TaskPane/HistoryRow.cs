using System.Globalization;

namespace Ag1.Desktop.Presentation.TaskPane;

/// <summary>One event of the session's journal as the History tab shows it (plan revision 79, C24): no payload.</summary>
/// <param name="Seq">Its sequence number in the journal.</param>
/// <param name="OccurredUtc">When it was recorded.</param>
/// <param name="Words">Its type in words.</param>
public sealed record HistoryRow(long Seq, DateTimeOffset OccurredUtc, string Words)
{
    /// <summary>Its sequence number as shown.</summary>
    public string SeqText => Seq.ToString("N0", CultureInfo.CurrentCulture);

    /// <summary>Its time of day, in local time.</summary>
    public string Time => OccurredUtc.ToLocalTime().ToString("HH:mm:ss", CultureInfo.CurrentCulture);

    /// <summary>What a screen reader says for the row, which opens the event in the Advanced tab (C26).</summary>
    public string AccessibleName => $"{SeqText}, {Time}, {Words}. Open in Advanced";

    /// <summary>The automation id of the row's button (C26).</summary>
    public string Id => string.Create(CultureInfo.InvariantCulture, $"details.history.{Seq}");
}
