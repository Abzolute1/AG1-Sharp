using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;

namespace Ag1.Desktop.Presentation.Shell;

/// <summary>
/// The command palette (v11, stage C): one field that finds sessions by their title and workspace, and the window's commands. It
/// works on what was there when it opened, so that nothing moves under the pointer while it is open; only the query changes the
/// results. With no query it lists the sessions that wait for the owner first, then the newest, then the commands.
/// </summary>
public sealed partial class PaletteViewModel : ObservableObject
{
    /// <summary>How many sessions the empty query lists before the commands.</summary>
    public const int RecentSessions = 6;

    /// <summary>The most results the palette shows.</summary>
    public const int MostResults = 50;

    private IReadOnlyList<PaletteEntry> _sessions = [];
    private IReadOnlyList<PaletteEntry> _commands = [];

    /// <summary>The results, best first.</summary>
    public ObservableCollection<PaletteEntry> Results { get; } = [];

    /// <summary>What the user typed.</summary>
    [ObservableProperty]
    public partial string Query { get; set; } = string.Empty;

    /// <summary>The result Enter runs; -1 with none.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(Selected))]
    public partial int SelectedIndex { get; set; } = -1;

    /// <summary>The result Enter runs; null with none.</summary>
    public PaletteEntry? Selected => SelectedIndex >= 0 && SelectedIndex < Results.Count ? Results[SelectedIndex] : null;

    /// <summary>What the palette says when nothing matches.</summary>
    public string EmptyText => Query.Trim().Length == 0 ? "Nothing to show yet." : "Nothing matches “" + Query.Trim() + "”.";

    /// <summary>Whether nothing matches, so that the palette says so.</summary>
    public bool IsEmpty => Results.Count == 0;

    /// <summary>
    /// Opens on <paramref name="sessions"/>, the Host's list in its order, and <paramref name="commands"/>, those that can run now,
    /// with an empty query.
    /// </summary>
    public void Open(IReadOnlyList<SessionItem> sessions, IReadOnlyList<PaletteEntry> commands)
    {
        ArgumentNullException.ThrowIfNull(sessions);
        ArgumentNullException.ThrowIfNull(commands);

        // Newest first, the Host's order reversed; the empty query brings what waits for the owner to the top.
        _sessions = [.. sessions.Reverse().Select(PaletteEntry.Of)];
        _commands = commands;
        if (Query.Length == 0)
        {
            Find();
        }
        else
        {
            Query = string.Empty;
        }
    }

    /// <summary>Moves the selection by <paramref name="step"/>: one step wraps at either end, a page stops there.</summary>
    public void Move(int step)
    {
        if (Results.Count == 0)
        {
            SelectedIndex = -1;
            return;
        }

        if (Math.Abs(step) > 1)
        {
            SelectedIndex = Math.Clamp(SelectedIndex + step, 0, Results.Count - 1);
            return;
        }

        int next = (SelectedIndex + step) % Results.Count;
        SelectedIndex = next < 0 ? next + Results.Count : next;
    }

    /// <summary>Selects the first result, or the last.</summary>
    public void MoveTo(bool first) => SelectedIndex = Results.Count == 0 ? -1 : first ? 0 : Results.Count - 1;

    partial void OnQueryChanged(string value) => Find();

    /// <summary>The results of the query, best first; the first is selected.</summary>
    private void Find()
    {
        string query = Query.Trim();
        IEnumerable<PaletteEntry> found = query.Length == 0
            ? [.. _sessions.Where(static entry => entry.Trailing is "Approval" or "Review"), .. _sessions.Where(static entry => entry.Trailing is not ("Approval" or "Review")).Take(RecentSessions), .. _commands]
            : Ranked(query);
        Results.Clear();
        foreach (PaletteEntry entry in found.Take(MostResults))
        {
            Results.Add(entry);
        }

        SelectedIndex = Results.Count == 0 ? -1 : 0;
        OnPropertyChanged(nameof(Selected));
        OnPropertyChanged(nameof(IsEmpty));
        OnPropertyChanged(nameof(EmptyText));
    }

    /// <summary>Every entry the query matches, best first; of equal ones, a session before a command and the earlier listed first.</summary>
    private IEnumerable<PaletteEntry> Ranked(string query) =>
        _sessions.Concat(_commands)
            .Select((entry, order) => (Entry: entry, Order: order, Score: ScoreOf(query, entry)))
            .Where(static scored => scored.Score is not null)
            .OrderByDescending(static scored => scored.Score)
            .ThenBy(static scored => scored.Entry.IsSession ? 0 : 1)
            .ThenBy(static scored => scored.Order)
            .Select(static scored => scored.Entry);

    /// <summary>The title counts most; the detail and the keywords find an entry too, ranked lower.</summary>
    private static int? ScoreOf(string query, PaletteEntry entry)
    {
        int? title = FuzzyMatch.Score(query, entry.Title);
        int? detail = entry.Detail.Length > 0 ? FuzzyMatch.Score(query, entry.Detail) / 2 : null;
        int? keywords = entry.Keywords.Length > 0 ? FuzzyMatch.Score(query, entry.Keywords) / 3 : null;
        int? both = entry.Detail.Length > 0 ? FuzzyMatch.Score(query, entry.Title + " " + entry.Detail) * 3 / 4 : null;
        int?[] scores = [title, detail, keywords, both];
        return scores.Any(static score => score is not null) ? scores.Max() : null;
    }
}
