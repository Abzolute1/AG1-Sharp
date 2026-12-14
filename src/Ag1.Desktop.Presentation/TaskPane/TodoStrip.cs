using System.Collections.ObjectModel;
using System.Globalization;
using Ag1.Desktop.Presentation.Design;
using CommunityToolkit.Mvvm.ComponentModel;

namespace Ag1.Desktop.Presentation.TaskPane;

/// <summary>
/// The selected session's to-do list as one live list joined to the top of the message box (2026-12-10; it was the session panel's Todo
/// section). It shows while an item waits to be done, or while a turn runs and the list has items; a list whose items are all done or
/// dropped goes away once no turn runs, and the Record page keeps it. Each update of the list redraws it in place; nothing of it is written
/// into the transcript. Open, it says "To-do", its progress and its rows (<see cref="TodoFolding"/>); closed, one line with its progress and
/// the item in hand. Whether it is open is kept with the display preferences.
/// </summary>
public sealed partial class TodoStrip : ObservableObject
{
    private readonly DisplayPreferences _preferences;
    private IReadOnlyList<TodoLine> _todos = [];
    private bool _running;
    private bool _doneOpen;
    private bool _moreOpen;

    public TodoStrip(DisplayPreferences preferences)
    {
        ArgumentNullException.ThrowIfNull(preferences);
        _preferences = preferences;
        IsOpen = preferences.TodoOpen;
    }

    /// <summary>The rows the open list shows.</summary>
    public ObservableCollection<TodoRow> Rows { get; } = [];

    /// <summary>Whether the list shows at all (<see cref="Shows"/>).</summary>
    [ObservableProperty]
    public partial bool IsShown { get; private set; }

    /// <summary>Whether the list is open, its rows shown; closed, it is one line.</summary>
    [ObservableProperty]
    public partial bool IsOpen { get; private set; }

    /// <summary>The list's progress: <c>3 of 7</c>, done of the items not dropped.</summary>
    [ObservableProperty]
    public partial string Progress { get; private set; } = string.Empty;

    /// <summary>The closed list's line: the item in hand, else the next one, else that all is done.</summary>
    [ObservableProperty]
    public partial string Line { get; private set; } = string.Empty;

    /// <summary>The item in hand; empty when none is. A screen reader hears it when it changes, and only then.</summary>
    [ObservableProperty]
    public partial string InHand { get; private set; } = string.Empty;

    /// <summary>What a screen reader says of the list: its progress and the item in hand.</summary>
    [ObservableProperty]
    public partial string AccessibleName { get; private set; } = "To-do";

    /// <summary>What a screen reader says of the control that opens and closes the list.</summary>
    public string ToggleName => IsOpen ? "Hide the to-do items" : "Show the to-do items";

    /// <summary>
    /// Whether a list shows: while one of its items is in hand or not started, or while a turn runs and it has items not dropped. A turn
    /// that stopped with items open leaves it showing, since that is where the work stopped.
    /// </summary>
    public static bool Shows(IReadOnlyList<TodoLine> todos, bool running)
    {
        ArgumentNullException.ThrowIfNull(todos);
        return todos.Any(static item => TodoFolding.IsOpen(item.Status)) || (running && todos.Any(static item => !TodoFolding.IsCancelled(item.Status)));
    }

    /// <summary>The progress of <paramref name="todos"/>: <c>3 of 7</c>, done of the items not dropped; empty when there are none.</summary>
    public static string ProgressOf(IReadOnlyList<TodoLine> todos)
    {
        ArgumentNullException.ThrowIfNull(todos);
        int counted = todos.Count(static item => !TodoFolding.IsCancelled(item.Status));
        int done = todos.Count(static item => TodoFolding.IsDone(item.Status));
        return counted == 0 ? string.Empty : string.Create(CultureInfo.CurrentCulture, $"{done} of {counted}");
    }

    /// <summary>The closed list's line for <paramref name="todos"/>: the item in hand, else <c>Next: </c> and the first not started, else <c>All done</c>.</summary>
    public static string LineOf(IReadOnlyList<TodoLine> todos)
    {
        ArgumentNullException.ThrowIfNull(todos);
        if (todos.FirstOrDefault(static item => TodoFolding.IsInHand(item.Status)) is { } hand)
        {
            return hand.Text;
        }

        return todos.FirstOrDefault(static item => TodoFolding.IsOpen(item.Status)) is { } next ? "Next: " + next.Text : "All done";
    }

    /// <summary>Shows <paramref name="todos"/>, the session's list as the Host read it, while a turn runs or not.</summary>
    public void Show(IReadOnlyList<TodoLine> todos, bool running)
    {
        ArgumentNullException.ThrowIfNull(todos);
        _todos = [.. todos];
        _running = running;
        Refresh();
    }

    /// <summary>Another session was opened: its list starts with both folds closed.</summary>
    public void Clear()
    {
        _doneOpen = _moreOpen = false;
        Show([], running: false);
    }

    /// <summary>Opens or closes the list, and keeps the choice.</summary>
    public void Toggle()
    {
        IsOpen = !IsOpen;
        _preferences.TodoOpen = IsOpen;
        OnPropertyChanged(nameof(ToggleName));
    }

    /// <summary>Opens or closes the fold <paramref name="kind"/> (<see cref="TodoRow.DoneFold"/> or <see cref="TodoRow.MoreFold"/>).</summary>
    public void ToggleFold(string kind)
    {
        if (string.Equals(kind, TodoRow.DoneFold, StringComparison.Ordinal))
        {
            _doneOpen = !_doneOpen;
        }
        else if (string.Equals(kind, TodoRow.MoreFold, StringComparison.Ordinal))
        {
            _moreOpen = !_moreOpen;
        }

        Refresh();
    }

    private void Refresh()
    {
        TodoFolding.Sync(Rows, TodoFolding.Rows(_todos, _doneOpen, _moreOpen));
        Progress = ProgressOf(_todos);
        Line = LineOf(_todos);
        InHand = _todos.FirstOrDefault(static item => TodoFolding.IsInHand(item.Status))?.Text ?? string.Empty;
        AccessibleName = InHand.Length > 0 ? "To-do, " + Progress + " done. Now: " + InHand : "To-do, " + Progress + " done";
        IsShown = Shows(_todos, _running);
    }
}
