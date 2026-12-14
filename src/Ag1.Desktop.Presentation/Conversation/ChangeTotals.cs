namespace Ag1.Desktop.Presentation.Conversation;

/// <summary>
/// The files a session changed, gathered from its turns' change cards (C26) for the right panel (plan revision 88,
/// design notes C33): one row per path in the order it was first changed, its lines added and removed
/// summed, and unknown when any turn could not count them.
/// </summary>
public static class ChangeTotals
{
    public static IReadOnlyList<ChangeRow> Of(IEnumerable<TurnItem> turns)
    {
        ArgumentNullException.ThrowIfNull(turns);
        var order = new List<string>();
        var rows = new Dictionary<string, ChangeRow>(StringComparer.Ordinal);
        foreach (ChangeRow change in turns.SelectMany(static turn => turn.ChangeRows))
        {
            if (rows.TryGetValue(change.Path, out ChangeRow? seen))
            {
                rows[change.Path] = seen with
                {
                    Kind = change.Kind,
                    Changes = seen.Changes + change.Changes,
                    Added = seen.Added + change.Added,
                    Removed = seen.Removed + change.Removed,
                };
            }
            else
            {
                order.Add(change.Path);
                rows[change.Path] = change;
            }
        }

        return [.. order.Select(path => rows[path])];
    }
}
