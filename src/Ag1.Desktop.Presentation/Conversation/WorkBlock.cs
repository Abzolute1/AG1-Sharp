using System.Collections.ObjectModel;
using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;

namespace Ag1.Desktop.Presentation.Conversation;

/// <summary>
/// A run of tool calls between the model's words (C22; Session-v11: the work list; the owner, 2026-12-04): one quiet line that says
/// what the run did ("Read 3 files, ran 2 commands, edited NOTES.md"), over thin single rows. It is folded to its line from the start,
/// while its turn runs as well: the line grows as steps finish, and what runs now is said once, by the running line under the turn. The
/// reader may open or close it at any time; it then stays as they left it, through every later read of the Host. A long run of rows of
/// one kind shows its first <see cref="RunShown"/> and a row that opens the rest. Its rows are kept in place and changed as their calls
/// run and end.
/// </summary>
public sealed partial class WorkBlock : TranscriptBlock
{
    /// <summary>How many rows of a long run of one kind show before the rest are behind "8 more".</summary>
    public const int RunShown = 3;

    /// <summary>The shortest run of rows of one kind that is folded behind "N more".</summary>
    public const int RunFolded = 6;

    private bool _toggled;
    private bool _allRows;
    private DateTimeOffset? _ended;
    private IReadOnlyList<string> _kinds = [];

    internal WorkBlock(string turnId, string key, int ordinal)
        : base(turnId, key)
    {
        AutomationId = ordinal == 1
            ? $"conversation.work.{turnId}"
            : string.Create(CultureInfo.InvariantCulture, $"conversation.work.{turnId}.{ordinal}");
    }

    /// <summary>The small symbol beside the collapsed activity, independent of any model-supplied label.</summary>
    [ObservableProperty]
    public partial WorkSymbol Symbol { get; private set; }

    /// <summary>Its calls, in order.</summary>
    public ObservableCollection<WorkRow> Rows { get; } = [];

    /// <summary>Its line: "Worked for 38s · read 2 files, ran 2 commands, edited NOTES.md", or "Added 11 to-dos".</summary>
    [ObservableProperty]
    public partial string Summary { get; private set; } = string.Empty;

    /// <summary>Whether its rows show.</summary>
    [ObservableProperty]
    public partial bool IsExpanded { get; private set; }

    /// <summary>What a screen reader says for its line: the line and how many steps it holds.</summary>
    [ObservableProperty]
    public partial string AutomationName { get; private set; } = string.Empty;

    /// <summary>The automation id of its line: <c>conversation.work.{turn}</c> for a turn's first group.</summary>
    public string AutomationId { get; }

    /// <summary>The index of the row after which "N more" shows, while a long run is folded; -1 otherwise.</summary>
    [ObservableProperty]
    public partial int FoldAfter { get; private set; } = -1;

    /// <summary>What the row that opens a folded run says: "8 more"; empty when nothing is folded.</summary>
    [ObservableProperty]
    public partial string MoreRows { get; private set; } = string.Empty;

    /// <summary>The automation id of the row that opens a folded run.</summary>
    public string MoreRowsId => AutomationId + ".more";

    /// <summary>The reader opens or closes it; it stays as they left it.</summary>
    public void Toggle()
    {
        _toggled = true;
        IsExpanded = !IsExpanded;
    }

    /// <summary>Opens the group for the reader, as a choice of theirs: it stays open.</summary>
    public void Open()
    {
        _toggled = true;
        IsExpanded = true;
    }

    /// <summary>Reveals the last change to this path, including rows behind the fold.</summary>
    internal WorkRow? Reveal(string path)
    {
        WorkRow? row = Rows.LastOrDefault(candidate => string.Equals(candidate.ChangedPath, path, StringComparison.Ordinal));
        if (row is not null)
        {
            Open();
            if (row.IsFolded)
            {
                ShowAllRows();
            }

            row.Open();
        }

        return row;
    }

    /// <summary>The reader shows the rows behind "N more"; they stay shown.</summary>
    public void ShowAllRows()
    {
        _allRows = true;
        Fold();
    }

    /// <summary>
    /// The sites its web steps drew on, one mark a site, for its line (2026-12-03): the sources of the answer at a glance, each icon as
    /// it arrives. Empty when it has no web step.
    /// </summary>
    [ObservableProperty]
    public partial IReadOnlyList<SiteMark> Marks { get; private set; } = [];

    /// <summary>How many more sites there are than its line shows, as <c>+N</c>; empty when it shows them all.</summary>
    [ObservableProperty]
    public partial string MarksMore { get; private set; } = string.Empty;

    /// <summary>When the desktop first saw one of its calls running. Null when it never did.</summary>
    public DateTimeOffset? Since { get; private set; }

    /// <summary>Whether one of its calls runs.</summary>
    [ObservableProperty]
    public partial bool IsRunning { get; private set; }

    /// <summary>How long the desktop watched it work, from its first running call to the end of its last; null when it did not see both.</summary>
    internal long? WatchedMs => Since is { } since && _ended is { } ended ? (long)(ended - since).TotalMilliseconds : null;

    /// <summary>The row at <paramref name="index"/>, made when the group has fewer.</summary>
    internal WorkRow Row(int index, string automationId)
    {
        while (Rows.Count <= index)
        {
            var row = new WorkRow(automationId);
            row.PropertyChanged += (_, changed) =>
            {
                if (string.Equals(changed.PropertyName, nameof(WorkRow.Marks), StringComparison.Ordinal))
                {
                    Gather();
                }
            };
            Rows.Add(row);
        }

        return Rows[index];
    }

    /// <summary>Keeps the first <paramref name="count"/> rows.</summary>
    internal void Keep(int count)
    {
        while (Rows.Count > count)
        {
            Rows.RemoveAt(Rows.Count - 1);
        }

        Gather();
    }

    /// <summary>Notes at <paramref name="now"/> whether a call of it runs: the first sight starts its clock, the first sight of all ended stops it.</summary>
    internal void Watch(bool running, DateTimeOffset now)
    {
        if (running)
        {
            Since ??= now;
            _ended = null;
        }
        else if (Since is not null)
        {
            _ended ??= now;
        }
    }

    /// <summary>Sets its line and whether a call runs; whether it is open stays the reader's, folded until they open it.</summary>
    internal void Settle(string summary, bool running, IReadOnlyList<string> kinds)
    {
        Symbol = (kinds.Count > 0 ? kinds[0] : null) switch
        {
            ToolKinds.Run or ToolKinds.Job => WorkSymbol.Terminal,
            ToolKinds.Search or ToolKinds.Web or ToolKinds.ConnectedSearch => WorkSymbol.Search,
            ToolKinds.Write or ToolKinds.Edit => WorkSymbol.Edit,
            ToolKinds.Read or ToolKinds.Page or ToolKinds.List => WorkSymbol.Document,
            ToolKinds.Check or ToolKinds.Goal or ToolKinds.TodoUpdate => WorkSymbol.Check,
            _ => WorkSymbol.Steps,
        };
        Summary = summary;
        IsRunning = running;
        AutomationName = summary + " · " + (Rows.Count == 1 ? "1 step" : string.Create(CultureInfo.CurrentCulture, $"{Rows.Count} steps"));
        if (!_toggled)
        {
            IsExpanded = false;
        }

        _kinds = kinds;
        Fold();
    }

    /// <summary>Folds the longest run of rows of one kind, from <see cref="RunFolded"/> rows, behind "N more", until the reader shows them all.</summary>
    private void Fold()
    {
        (int start, int length) = (0, 0);
        for (int index = 0, run = 0; index < _kinds.Count && index < Rows.Count; index++)
        {
            run = index > 0 && string.Equals(_kinds[index], _kinds[index - 1], StringComparison.Ordinal) ? run + 1 : 1;
            if (run > length)
            {
                (start, length) = (index - run + 1, run);
            }
        }

        bool fold = !_allRows && length >= RunFolded;
        for (int index = 0; index < Rows.Count; index++)
        {
            Rows[index].IsFolded = fold && index >= start + RunShown && index < start + length;
        }

        FoldAfter = fold ? start + RunShown - 1 : -1;
        MoreRows = fold ? string.Create(CultureInfo.CurrentCulture, $"{length - RunShown} more") : string.Empty;
    }

    /// <summary>Its rows' sites, one mark a site, in the order they first appear.</summary>
    private void Gather()
    {
        IReadOnlyList<SiteMark> marks = [.. Rows.SelectMany(static row => row.Marks).DistinctBy(static mark => mark.Site.ShownHost, StringComparer.OrdinalIgnoreCase)];
        if (!marks.SequenceEqual(Marks))
        {
            Marks = marks;
        }

        MarksMore = marks.Count > WorkRow.MarksShown ? string.Create(CultureInfo.CurrentCulture, $"+{marks.Count - WorkRow.MarksShown}") : string.Empty;
    }
}
