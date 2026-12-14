using System.Collections.ObjectModel;
using System.Globalization;

namespace Ag1.Desktop.Presentation.TaskPane;

/// <summary>
/// Which rows the live to-do list over the message box shows (2026-12-10), so that a long list never buries the item in hand. Cancelled
/// items are never shown. A list of up to <see cref="MostRows"/> items shows whole. A longer one folds its finished items into one line
/// ("12 done") at its top, and, when the rest still do not fit, shows the item in hand and the pending items after it, folding the rest into
/// one line at its foot ("5 more"); either line opens what it holds on a click. The list never grows past <see cref="ListHeight"/>: past it
/// it scrolls.
/// </summary>
public static class TodoFolding
{
    /// <summary>The most rows a folded list shows, its fold lines included.</summary>
    public const int MostRows = 7;

    /// <summary>The status of an item in hand, as the Host sends it.</summary>
    public const string InProgress = "inProgress";

    /// <summary>The status of a finished item.</summary>
    public const string Done = "done";

    /// <summary>The status of a dropped item, never shown in the live list.</summary>
    public const string Cancelled = "cancelled";

    /// <summary>Whether <paramref name="status"/> is finished.</summary>
    public static bool IsDone(string status) => string.Equals(status, Done, StringComparison.Ordinal);

    /// <summary>Whether <paramref name="status"/> is dropped.</summary>
    public static bool IsCancelled(string status) => string.Equals(status, Cancelled, StringComparison.Ordinal);

    /// <summary>Whether <paramref name="status"/> is the item in hand.</summary>
    public static bool IsInHand(string status) => string.Equals(status, InProgress, StringComparison.Ordinal);

    /// <summary>Whether <paramref name="status"/> still waits to be done: in hand or not started.</summary>
    public static bool IsOpen(string status) => !IsDone(status) && !IsCancelled(status);

    /// <summary>
    /// The greatest height of the list's items in a window <paramref name="windowHeight"/> high: a quarter of it, between 72 px (three rows)
    /// and 216 px, so that the list never pushes the conversation off a small window.
    /// </summary>
    public static double ListHeight(double windowHeight) =>
        double.IsFinite(windowHeight) ? Math.Clamp(Math.Floor(windowHeight / 4), 72, 216) : 216;

    /// <summary>The rows of <paramref name="todos"/>, with the finished fold and the pending fold open or not.</summary>
    public static IReadOnlyList<TodoRow> Rows(IReadOnlyList<TodoLine> todos, bool doneOpen, bool moreOpen)
    {
        ArgumentNullException.ThrowIfNull(todos);
        List<TodoLine> kept = [.. todos.Where(static item => !IsCancelled(item.Status))];
        if (kept.Count <= MostRows)
        {
            return [.. kept.Select(TodoRow.Of)];
        }

        var rows = new List<TodoRow>(MostRows + 2);
        List<TodoLine> done = [.. kept.Where(static item => IsDone(item.Status))];
        List<TodoLine> rest = [.. kept.Where(static item => !IsDone(item.Status))];
        int budget = MostRows;
        if (done.Count > 0)
        {
            string count = done.Count.ToString(CultureInfo.CurrentCulture);
            rows.Add(new TodoRow(TodoRow.DoneFold, count + " done", string.Empty, doneOpen, (doneOpen ? "Hide the " : "Show the ") + count + (done.Count == 1 ? " done item" : " done items")));
            if (doneOpen)
            {
                rows.AddRange(done.Select(TodoRow.Of));
            }

            budget--;
        }

        if (rest.Count <= budget)
        {
            rows.AddRange(rest.Select(TodoRow.Of));
            return rows;
        }

        if (moreOpen)
        {
            rows.AddRange(rest.Select(TodoRow.Of));
            rows.Add(new TodoRow(TodoRow.MoreFold, "Show fewer", string.Empty, Open: true, "Show fewer items"));
            return rows;
        }

        // The item in hand and the pending ones after it; from the top when it is among the first few.
        int shown = budget - 1;
        int hand = rest.FindIndex(static item => IsInHand(item.Status));
        int start = hand < shown ? 0 : Math.Min(hand, rest.Count - shown);
        rows.AddRange(rest.Skip(start).Take(shown).Select(TodoRow.Of));
        int hidden = rest.Count - shown;
        string more = hidden.ToString(CultureInfo.CurrentCulture);
        rows.Add(new TodoRow(TodoRow.MoreFold, more + " more", string.Empty, Open: false, "Show " + more + (hidden == 1 ? " more item" : " more items")));
        return rows;
    }

    /// <summary>
    /// Makes <paramref name="rows"/> hold <paramref name="next"/>, replacing only the rows that differ and adding or removing at the end, so
    /// that a status change updates the list in place.
    /// </summary>
    public static void Sync(ObservableCollection<TodoRow> rows, IReadOnlyList<TodoRow> next)
    {
        ArgumentNullException.ThrowIfNull(rows);
        ArgumentNullException.ThrowIfNull(next);
        for (int index = 0; index < next.Count; index++)
        {
            if (index == rows.Count)
            {
                rows.Add(next[index]);
            }
            else if (!Equals(rows[index], next[index]))
            {
                rows[index] = next[index];
            }
        }

        while (rows.Count > next.Count)
        {
            rows.RemoveAt(rows.Count - 1);
        }
    }
}
