using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;

namespace Ag1.Desktop.Presentation.Shell;

/// <summary>
/// One session's row in the sidebar (v11; audit D13): a stable object for the session's life in the list. What the Host reports
/// of it later updates this row in place, so that its container, the selection and the list's scroll position stay where they
/// are; nothing here is the desktop's own (C3). It says its state with a glyph and a word, never by colour alone.
/// </summary>
public sealed partial class SessionRow : ObservableObject
{
    private DateTimeOffset _now;

    /// <summary>A row for <paramref name="item"/>, its age as of <paramref name="now"/>.</summary>
    public SessionRow(SessionItem item, DateTimeOffset now)
    {
        ArgumentNullException.ThrowIfNull(item);
        Item = item;
        SessionId = item.SessionId;
        _now = now;
    }

    /// <summary>The session's id; a row never changes its session.</summary>
    public string SessionId { get; }

    /// <summary>What the Host reported of the session last.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(Title), nameof(Trailing), nameof(Glyph), nameof(IsWaiting), nameof(IsRunning), nameof(IsClosed), nameof(AccessibleName), nameof(TrailingIsStrong), nameof(IsProminent), nameof(IsPinned), nameof(IsArchived))]
    public partial SessionItem Item { get; private set; }

    /// <summary>The session's name: the Host's title, or a placeholder until there is one.</summary>
    public string Title => Item.Name;

    /// <summary>The glyph before the title: <c>running</c> (the tesseract spinner), <c>waiting</c> (a filled square) or <c>none</c>.</summary>
    public string Glyph => IsWaiting ? "waiting" : IsRunning ? "running" : "none";

    /// <summary>Whether the session waits for the owner: a question of it, or a review.</summary>
    public bool IsWaiting => Item.NeedsOwner || Item.IsAsking || Item.Run is "stalled" or "paused" or "pausedAtLimit";

    /// <summary>Whether a turn of the session runs now: the Host reads it open, or was sent one that has not ended.</summary>
    public bool IsRunning => Item.IsBusy;

    /// <summary>Whether the session is closed, so that its row reads a step quieter.</summary>
    public bool IsClosed => Item.IsClosed;

    /// <summary>Whether the owner pinned it to the top.</summary>
    public bool IsPinned => Item.Facts.Pinned;

    /// <summary>Whether it is archived, listed under Archived and reading a step quieter.</summary>
    public bool IsArchived => Item.Facts.Archived;

    /// <summary>
    /// Whether its session is the one open now, so that the row reads as selected: true of one row at most (<see cref="SessionGroups.Open"/>).
    /// The sidebar draws the selected look from this alone, never from the list control's own selection or pointer states.
    /// </summary>
    [ObservableProperty]
    public partial bool IsOpen { get; set; }

    /// <summary>Whether its title is being edited in place; the view's own state, never the Host's.</summary>
    [ObservableProperty]
    public partial bool IsRenaming { get; set; }

    /// <summary>Whether the title reads in the medium weight and the foreground colour: while it runs or waits for the owner.</summary>
    public bool IsProminent => IsWaiting || IsRunning;

    /// <summary>
    /// What the row says at its end: what waits (<c>Approval</c>, <c>Review</c>, <c>Stalled</c>), <c>Closed</c>, its goal (<c>Goal</c>
    /// while one is at work, <c>Done</c> once it is; row D-P8-87), or how long ago it was active.
    /// </summary>
    public string Trailing => Item switch
    {
        { Run: "reviewRequired" } => "Review",
        { IsAsking: true } => "Approval",
        { Run: "stalled" } => "Stalled",
        { Run: "paused" } => "Paused",
        { Run: "pausedAtLimit" } => "At limit",
        { IsClosed: true } => "Closed",
        { Facts.GoalAtWork: true } => "Goal",
        { Facts.GoalDone: true } => "Done",
        { LastActivityUtc: { } last } => AgeOf(_now - last, last),
        _ => string.Empty,
    };

    /// <summary>Whether the end of the row reads in the foreground colour: when it says what waits for the owner.</summary>
    public bool TrailingIsStrong => IsWaiting;

    /// <summary>What a screen reader says for the row: its name, its workspace, its state in words and how long ago it was active.</summary>
    public string AccessibleName => string.Join(
        ", ",
        new[] { Title, Item.WorkspaceName.Length > 0 ? "in " + Item.WorkspaceName : string.Empty, IsWaiting && !Item.NeedsOwner ? "waiting for you" : IsRunning && !Item.IsRunning ? "working" : Item.StateWords, IsPinned ? "pinned" : string.Empty, IsArchived ? "archived" : string.Empty, IsWaiting || IsClosed ? string.Empty : Trailing }
            .Where(static part => part.Length > 0));

    /// <summary>
    /// Makes the row say what <paramref name="latest"/> reports, raising a change only for what differs; false when nothing did.
    /// </summary>
    public bool Update(SessionItem latest)
    {
        ArgumentNullException.ThrowIfNull(latest);
        if (!string.Equals(latest.SessionId, SessionId, StringComparison.Ordinal))
        {
            throw new ArgumentException("A row keeps its session.", nameof(latest));
        }

        if (latest == Item)
        {
            return false;
        }

        Item = latest;
        return true;
    }

    /// <summary>Moves the row's clock to <paramref name="now"/>, so that its age stays true while it is shown.</summary>
    public void Tick(DateTimeOffset now)
    {
        string before = Trailing;
        _now = now;
        if (!string.Equals(before, Trailing, StringComparison.Ordinal))
        {
            OnPropertyChanged(nameof(Trailing));
            OnPropertyChanged(nameof(AccessibleName));
        }
    }

    /// <summary>
    /// An age as the row says it: <c>now</c>, <c>4m</c>, <c>2h</c>, the weekday within the week, else the day and month.
    /// </summary>
    public static string AgeOf(TimeSpan ago, DateTimeOffset when)
    {
        CultureInfo culture = CultureInfo.CurrentCulture;
        return ago.TotalMinutes switch
        {
            < 1 => "now",
            < 60 => ((int)ago.TotalMinutes).ToString(culture) + "m",
            < 24 * 60 => ((int)ago.TotalHours).ToString(culture) + "h",
            < 7 * 24 * 60 => when.ToLocalTime().ToString("ddd", culture),
            _ => when.ToLocalTime().ToString("d MMM", culture),
        };
    }
}
