using System.Collections.ObjectModel;
using System.Collections.Specialized;
using Ag1.Desktop.Presentation.Design;
using Ag1.Desktop.Presentation.TaskPane;
using Ag1.Testing.Manifest;

namespace Ag1.Desktop.Tests.TaskPane;

/// <summary>
/// The live to-do list joined to the message box (2026-12-10): when it shows, its words, which rows a long list folds, that an update
/// replaces only the rows that changed, and that whether it is open is kept with the display preferences. Lists are test data.
/// </summary>
public sealed class TodoStripTests
{
    [Fact]
    public void It_shows_while_an_item_waits_or_while_a_turn_runs_with_items_and_goes_when_all_is_settled_and_no_turn_runs()
    {
        // Nothing to show.
        Assert.False(TodoStrip.Shows([], running: false));
        Assert.False(TodoStrip.Shows([], running: true));

        // An item in hand or not started shows it, a turn running or not: a turn that stopped with items open leaves it where the work stopped.
        Assert.True(TodoStrip.Shows([Item("One", "open")], running: false));
        Assert.True(TodoStrip.Shows([Item("One", "done"), Item("Two", "inProgress")], running: false));
        Assert.True(TodoStrip.Shows([Item("One", "done"), Item("Two", "open")], running: true));

        // All done or dropped: it shows while the turn runs, and goes when it ends.
        Assert.True(TodoStrip.Shows([Item("One", "done"), Item("Two", "cancelled")], running: true));
        Assert.False(TodoStrip.Shows([Item("One", "done"), Item("Two", "cancelled")], running: false));

        // A list of dropped items alone has nothing to show, even while a turn runs.
        Assert.False(TodoStrip.Shows([Item("One", "cancelled")], running: true));
    }

    [Fact]
    public void Its_words_are_the_progress_of_the_items_not_dropped_and_the_item_in_hand_or_the_next()
    {
        TodoLine[] list = [Item("Read the notes", "done"), Item("Sort them by date", "inProgress"), Item("Run the tests", "open"), Item("Ask the owner", "cancelled")];
        Assert.Equal("1 of 3", TodoStrip.ProgressOf(list));
        Assert.Equal("Sort them by date", TodoStrip.LineOf(list));
        Assert.Equal("Next: Run the tests", TodoStrip.LineOf([Item("Read the notes", "done"), Item("Run the tests", "open")]));
        Assert.Equal("All done", TodoStrip.LineOf([Item("Read the notes", "done"), Item("Ask the owner", "cancelled")]));
        Assert.Equal(string.Empty, TodoStrip.ProgressOf([Item("Ask the owner", "cancelled")]));

        var strip = new TodoStrip(DisplayPreferences.InMemory());
        strip.Show(list, running: true);
        Assert.Equal((true, "1 of 3", "Sort them by date", "Sort them by date"), (strip.IsShown, strip.Progress, strip.Line, strip.InHand));
        Assert.Equal("To-do, 1 of 3 done. Now: Sort them by date", strip.AccessibleName);
        Assert.Equal(["Done: Read the notes", "In progress: Sort them by date", "Not started: Run the tests"], strip.Rows.Select(static row => row.AccessibleName), StringComparer.Ordinal);

        strip.Show([Item("Read the notes", "done"), Item("Sort them by date", "done")], running: false);
        Assert.Equal((false, "2 of 2", string.Empty), (strip.IsShown, strip.Progress, strip.InHand));
        Assert.Equal("To-do, 2 of 2 done", strip.AccessibleName);
    }

    [Fact]
    public void Seven_items_show_whole_and_cancelled_ones_are_never_shown()
    {
        IReadOnlyList<TodoRow> seven = TodoFolding.Rows(List(done: 3, hand: true, open: 3), doneOpen: false, moreOpen: false);
        Assert.Equal(7, seven.Count);
        Assert.All(seven, static row => Assert.True(row.IsItem));

        // Nine items, two of them dropped, are seven to show.
        TodoLine[] nine = [.. List(done: 3, hand: true, open: 3), Item("Dropped one", "cancelled"), Item("Dropped two", "cancelled")];
        IReadOnlyList<TodoRow> kept = TodoFolding.Rows(nine, doneOpen: false, moreOpen: false);
        Assert.Equal(7, kept.Count);
        Assert.DoesNotContain(kept, static row => row.Text.StartsWith("Dropped", StringComparison.Ordinal));
    }

    [Fact]
    public void Eight_items_fold_the_done_ones_into_one_line_and_the_rest_past_the_first_few_into_another()
    {
        // Two done: their line and the six others are seven rows.
        Assert.Equal(["2 done", "Item in hand", "Open 1", "Open 2", "Open 3", "Open 4", "Open 5"], Texts(TodoFolding.Rows(List(done: 2, hand: true, open: 5), false, false)), StringComparer.Ordinal);

        // One done: its line, the item in hand and four pending, and the two left in one line.
        Assert.Equal(["1 done", "Item in hand", "Open 1", "Open 2", "Open 3", "Open 4", "2 more"], Texts(TodoFolding.Rows(List(done: 1, hand: true, open: 6), false, false)), StringComparer.Ordinal);

        // None done: six items and one line for the rest.
        IReadOnlyList<TodoRow> none = TodoFolding.Rows(List(done: 0, hand: false, open: 8), false, false);
        Assert.Equal(["Open 1", "Open 2", "Open 3", "Open 4", "Open 5", "Open 6", "2 more"], Texts(none), StringComparer.Ordinal);
        Assert.Equal(("composer.todo.more", "Show 2 more items", false), (none[^1].FoldId, none[^1].AccessibleName, none[^1].Open));
    }

    [Fact]
    public void A_long_list_keeps_the_item_in_hand_and_the_next_few_in_view_and_each_fold_opens_on_its_own()
    {
        // Twenty items: twelve done, one in hand, seven to come.
        TodoLine[] twenty = List(done: 12, hand: true, open: 7);
        IReadOnlyList<TodoRow> folded = TodoFolding.Rows(twenty, doneOpen: false, moreOpen: false);
        Assert.Equal(["12 done", "Item in hand", "Open 1", "Open 2", "Open 3", "Open 4", "3 more"], Texts(folded), StringComparer.Ordinal);
        Assert.Equal(TodoFolding.MostRows, folded.Count);
        Assert.Equal(("composer.todo.done", "Show the 12 done items"), (folded[0].FoldId, folded[0].AccessibleName));

        // The done line opened: the twelve under it, in their order, and the rest folded as before.
        IReadOnlyList<TodoRow> done = TodoFolding.Rows(twenty, doneOpen: true, moreOpen: false);
        Assert.Equal(1 + 12 + 5 + 1, done.Count);
        Assert.Equal(("12 done", true, "Hide the 12 done items"), (done[0].Text, done[0].Open, done[0].AccessibleName));
        Assert.Equal(Enumerable.Range(1, 12).Select(static number => "Done " + number), Texts(done.Skip(1).Take(12)), StringComparer.Ordinal);

        // The pending line opened: all eight, and a line to show fewer.
        IReadOnlyList<TodoRow> more = TodoFolding.Rows(twenty, doneOpen: false, moreOpen: true);
        Assert.Equal(["12 done", "Item in hand", "Open 1", "Open 2", "Open 3", "Open 4", "Open 5", "Open 6", "Open 7", "Show fewer"], Texts(more), StringComparer.Ordinal);
        Assert.True(more[^1].Open);
    }

    [Fact]
    public void An_item_in_hand_deep_in_the_list_is_shown_first_with_the_ones_after_it()
    {
        // Thirty pending items, the twenty-first in hand: it and the five after it.
        TodoLine[] deep = [.. Enumerable.Range(1, 30).Select(static number => Item("Step " + number, number == 21 ? "inProgress" : "open"))];
        Assert.Equal(["Step 21", "Step 22", "Step 23", "Step 24", "Step 25", "Step 26", "24 more"], Texts(TodoFolding.Rows(deep, false, false)), StringComparer.Ordinal);

        // The last in hand: the window ends with it.
        TodoLine[] last = [.. Enumerable.Range(1, 30).Select(static number => Item("Step " + number, number == 30 ? "inProgress" : "open"))];
        Assert.Equal(["Step 25", "Step 26", "Step 27", "Step 28", "Step 29", "Step 30", "24 more"], Texts(TodoFolding.Rows(last, false, false)), StringComparer.Ordinal);

        // Among the first few: from the top.
        TodoLine[] early = [.. Enumerable.Range(1, 30).Select(static number => Item("Step " + number, number == 3 ? "inProgress" : "open"))];
        Assert.Equal("Step 1", TodoFolding.Rows(early, false, false)[0].Text);

        // Many done and many pending: the item in hand right under the done line.
        TodoLine[] many = List(done: 40, hand: true, open: 40);
        Assert.Equal(["40 done", "Item in hand", "Open 1", "Open 2", "Open 3", "Open 4", "36 more"], Texts(TodoFolding.Rows(many, false, false)), StringComparer.Ordinal);
    }

    [Fact]
    public void An_update_replaces_only_the_rows_that_changed()
    {
        var rows = new ObservableCollection<TodoRow>();
        TodoFolding.Sync(rows, TodoFolding.Rows(List(done: 1, hand: true, open: 2), false, false));
        TodoRow first = rows[0];
        var changes = new List<NotifyCollectionChangedAction>();
        rows.CollectionChanged += (_, args) => changes.Add(args.Action);

        // The item in hand is done and the next is taken: two rows replaced, the first kept as it was.
        TodoFolding.Sync(rows, TodoFolding.Rows([Item("Done 1", "done"), Item("Item in hand", "done"), Item("Open 1", "inProgress"), Item("Open 2", "open")], false, false));
        Assert.Same(first, rows[0]);
        Assert.Equal([NotifyCollectionChangedAction.Replace, NotifyCollectionChangedAction.Replace], changes);

        // Nothing changed: nothing is raised.
        changes.Clear();
        TodoFolding.Sync(rows, [.. rows]);
        Assert.Empty(changes);

        // Shorter, then longer.
        TodoFolding.Sync(rows, [.. rows.Take(2)]);
        Assert.Equal(2, rows.Count);
        TodoFolding.Sync(rows, TodoFolding.Rows(List(done: 0, hand: true, open: 3), false, false));
        Assert.Equal(["Item in hand", "Open 1", "Open 2", "Open 3"], Texts(rows), StringComparer.Ordinal);
    }

    [Fact]
    public void Open_or_closed_is_kept_with_the_display_preferences_and_another_session_starts_with_its_folds_closed()
    {
        string folder = TestManifest.CreateFolder("ag1s-desk-todo-");
        try
        {
            string file = Path.Combine(folder, "preferences.txt");
            DisplayPreferences preferences = DisplayPreferences.Load(file);
            var strip = new TodoStrip(preferences);
            Assert.Equal((true, "Hide the to-do items"), (strip.IsOpen, strip.ToggleName));

            strip.Toggle();
            Assert.Equal((false, "Show the to-do items"), (strip.IsOpen, strip.ToggleName));
            Assert.Contains("todo.open=False", File.ReadAllText(file), StringComparison.Ordinal);
            Assert.False(new TodoStrip(DisplayPreferences.Load(file)).IsOpen);

            strip.Toggle();
            Assert.True(DisplayPreferences.Load(file).TodoOpen);

            // A fold opened in one session is closed in the next.
            strip.Show(List(done: 12, hand: true, open: 7), running: true);
            strip.ToggleFold(TodoRow.DoneFold);
            Assert.True(strip.Rows[0].Open);
            strip.Clear();
            Assert.Equal((false, 0), (strip.IsShown, strip.Rows.Count));
            strip.Show(List(done: 12, hand: true, open: 7), running: true);
            Assert.False(strip.Rows[0].Open);
        }
        finally
        {
            TestManifest.DeleteFolder(folder);
        }
    }

    [Fact]
    public void The_rows_scroll_past_a_quarter_of_the_window_between_three_rows_and_216_px()
    {
        Assert.Equal(72, TodoFolding.ListHeight(200));
        Assert.Equal(150, TodoFolding.ListHeight(600));
        Assert.Equal(216, TodoFolding.ListHeight(1_200));
        Assert.Equal(216, TodoFolding.ListHeight(double.NaN));
    }

    private static TodoLine Item(string text, string status) => new(text, status);

    /// <summary><paramref name="done"/> done items, the item in hand when asked, then <paramref name="open"/> not started.</summary>
    private static TodoLine[] List(int done, bool hand, int open) =>
    [
        .. Enumerable.Range(1, done).Select(static number => Item("Done " + number, "done")),
        .. hand ? [Item("Item in hand", "inProgress")] : Array.Empty<TodoLine>(),
        .. Enumerable.Range(1, open).Select(static number => Item("Open " + number, "open")),
    ];

    private static IEnumerable<string> Texts(IEnumerable<TodoRow> rows) => rows.Select(static row => row.Text);
}
