using System.Collections.ObjectModel;
using System.Collections.Specialized;
using Ag1.Desktop.Presentation.Shell;

namespace Ag1.Desktop.Tests.Shell;

/// <summary>
/// How a refresh changes the session list (plan revision 70, C3 and C9): the list becomes the Host's, row for row, and
/// only the rows that changed are touched. The rows here are test data, built by hand.
/// </summary>
public sealed class SessionListTests
{
    private static SessionItem Row(string id, string state = "active") => new(id, "wsp_test", state, Tainted: false, Mode: null, Run: "idle");

    [Fact]
    public void A_row_the_Host_no_longer_reports_is_removed_and_the_others_stay_the_same_objects()
    {
        SessionItem a = Row("a");
        SessionItem c = Row("c");
        ObservableCollection<SessionItem> rows = [a, Row("b"), c];
        List<NotifyCollectionChangedAction> changes = Watch(rows);

        SessionRows.Reconcile(rows, [Row("a"), Row("c")]);

        Assert.Equal([a, c], rows);
        Assert.Same(a, rows[0]);
        Assert.Same(c, rows[1]);
        Assert.Equal([NotifyCollectionChangedAction.Remove], changes);
    }

    [Fact]
    public void A_new_row_is_inserted_where_the_Host_lists_it()
    {
        ObservableCollection<SessionItem> rows = [Row("a"), Row("c")];
        List<NotifyCollectionChangedAction> changes = Watch(rows);

        SessionRows.Reconcile(rows, [Row("a"), Row("b"), Row("c")]);

        Assert.Equal(["a", "b", "c"], rows.Select(static row => row.SessionId), StringComparer.Ordinal);
        Assert.Equal([NotifyCollectionChangedAction.Add], changes);
    }

    [Fact]
    public void A_row_the_Host_lists_elsewhere_is_moved_not_removed_and_added()
    {
        SessionItem c = Row("c");
        ObservableCollection<SessionItem> rows = [Row("a"), Row("b"), c];
        List<NotifyCollectionChangedAction> changes = Watch(rows);

        SessionRows.Reconcile(rows, [Row("c"), Row("a"), Row("b")]);

        Assert.Equal(["c", "a", "b"], rows.Select(static row => row.SessionId), StringComparer.Ordinal);
        Assert.Same(c, rows[0]);
        Assert.Equal([NotifyCollectionChangedAction.Move], changes);
    }

    [Fact]
    public void A_row_whose_session_changed_is_replaced_by_what_the_Host_reports_now()
    {
        ObservableCollection<SessionItem> rows = [Row("a"), Row("b")];
        List<NotifyCollectionChangedAction> changes = Watch(rows);

        SessionRows.Reconcile(rows, [Row("a"), Row("b", "closed")]);

        Assert.Equal("closed", rows[1].State);
        Assert.Equal([NotifyCollectionChangedAction.Replace], changes);
    }

    [Fact]
    public void A_refresh_that_finds_nothing_new_changes_nothing_and_an_empty_list_empties_it()
    {
        ObservableCollection<SessionItem> rows = [Row("a"), Row("b")];
        List<NotifyCollectionChangedAction> changes = Watch(rows);

        SessionRows.Reconcile(rows, [Row("a"), Row("b")]);
        Assert.Empty(changes);

        SessionRows.Reconcile(rows, []);
        Assert.Empty(rows);
    }

    private static List<NotifyCollectionChangedAction> Watch(ObservableCollection<SessionItem> rows)
    {
        var changes = new List<NotifyCollectionChangedAction>();
        rows.CollectionChanged += (_, args) => changes.Add(args.Action);
        return changes;
    }
}
