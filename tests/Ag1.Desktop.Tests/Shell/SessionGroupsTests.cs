using System.ComponentModel;
using Ag1.Desktop.Presentation.Shell;

namespace Ag1.Desktop.Tests.Shell;

/// <summary>
/// The sidebar's rows (v11, stage C; audit D13): grouped by workspace, kept as the same objects, and updated in place, so that a
/// turn that starts or ends, an approval, or a new event changes one row and nothing else moves. The rows are test data.
/// </summary>
public sealed class SessionGroupsTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 3, 12, 0, 0, TimeSpan.Zero);

    [Fact]
    public void A_turn_that_starts_or_ends_or_waits_changes_its_one_row_in_place_and_nothing_moves()
    {
        var grouped = new SessionGroups();
        SessionItem[] listed = [Item("ses_1", "notes"), Item("ses_2", "ag1"), Item("ses_3", "notes")];
        grouped.Reconcile(listed, Now);
        SessionGroup[] groups = [.. grouped.Groups];
        SessionRow[] rows = [.. grouped.Rows];
        List<string> structure = Watch(grouped);
        var changed = new List<string?>();
        grouped.Find("ses_1")!.PropertyChanged += (_, args) => changed.Add(args.PropertyName);

        grouped.Reconcile([listed[0] with { Run = "running" }, listed[1], listed[2]], Now);
        Assert.Equal(("running", "Running"), (grouped.Find("ses_1")!.Glyph, grouped.Find("ses_1")!.Item.StateWords));
        grouped.Reconcile([listed[0] with { Run = "needsApproval" }, listed[1], listed[2]], Now);
        grouped.Reconcile([listed[0] with { Run = "idle", LastActivityUtc = Now.AddMinutes(-4) }, listed[1], listed[2]], Now);

        Assert.Empty(structure);
        Assert.Equal(groups, grouped.Groups);
        Assert.Equal(rows, grouped.Rows);
        Assert.Contains(nameof(SessionRow.Trailing), changed, StringComparer.Ordinal);
        Assert.Contains(nameof(SessionRow.Glyph), changed, StringComparer.Ordinal);
        Assert.Equal(("none", "4m"), (grouped.Find("ses_1")!.Glyph, grouped.Find("ses_1")!.Trailing));
    }

    [Fact]
    public void The_newest_session_comes_first_in_its_workspace_and_its_workspace_first_and_a_session_that_leaves_takes_only_its_row()
    {
        var grouped = new SessionGroups();
        SessionItem[] listed = [Item("ses_1", "notes"), Item("ses_2", "ag1"), Item("ses_3", "site")];
        grouped.Reconcile(listed, Now);
        Assert.Equal(["site", "ag1", "notes"], grouped.Groups.Select(static group => group.Name), StringComparer.Ordinal);
        SessionRow ag1 = grouped.Find("ses_2")!;

        grouped.Reconcile([.. listed, Item("ses_4", "notes")], Now);
        Assert.Equal(["notes", "site", "ag1"], grouped.Groups.Select(static group => group.Name), StringComparer.Ordinal);
        Assert.Equal(["ses_4", "ses_1"], grouped.Groups[0].Select(static row => row.SessionId), StringComparer.Ordinal);
        Assert.Same(ag1, grouped.Find("ses_2"));

        grouped.Reconcile([listed[0], listed[1], Item("ses_4", "notes")], Now);
        Assert.Equal(["notes", "ag1"], grouped.Groups.Select(static group => group.Name), StringComparer.Ordinal);
        Assert.Null(grouped.Find("ses_3"));
        Assert.Same(ag1, grouped.Find("ses_2"));

        grouped.Reconcile([], Now);
        Assert.Empty(grouped.Groups);
    }

    [Fact]
    public void Previous_and_next_follow_the_sidebars_order_and_stop_at_its_ends()
    {
        var grouped = new SessionGroups();
        grouped.Reconcile([Item("ses_1", "notes"), Item("ses_2", "ag1"), Item("ses_3", "notes")], Now);
        Assert.Equal(["ses_3", "ses_1", "ses_2"], grouped.Rows.Select(static row => row.SessionId), StringComparer.Ordinal);

        Assert.Equal("ses_1", grouped.Beside("ses_3", 1)?.SessionId);
        Assert.Equal("ses_2", grouped.Beside("ses_1", 1)?.SessionId);
        Assert.Null(grouped.Beside("ses_2", 1));
        Assert.Null(grouped.Beside("ses_3", -1));
        Assert.Equal("ses_3", grouped.Beside(null, 1)?.SessionId);
        Assert.Equal("ses_2", grouped.Beside(null, -1)?.SessionId);
        Assert.Null(new SessionGroups().Beside(null, 1));
    }

    [Fact]
    public void A_row_says_its_name_a_placeholder_before_the_Host_has_one_and_what_waits_in_words()
    {
        var titled = new SessionRow(Item("ses_1", "notes") with { Heading = "Tidy the notes", Run = "running", LastActivityUtc = Now.AddMinutes(-4) }, Now);
        var fresh = new SessionRow(Item("ses_2", "notes"), Now);
        var closed = new SessionRow(Item("ses_3", "notes") with { State = "closed" }, Now);
        var approval = new SessionRow(Item("ses_4", "ag1") with { Heading = "Fix the parser", Run = "needsApproval" }, Now);
        var review = new SessionRow(Item("ses_5", "ag1") with { Run = "reviewRequired" }, Now);

        Assert.Equal(("Tidy the notes", "4m", "running", false), (titled.Title, titled.Trailing, titled.Glyph, titled.TrailingIsStrong));
        Assert.Equal(("New session", string.Empty, "none"), (fresh.Title, fresh.Trailing, fresh.Glyph));
        Assert.Equal(("Untitled session", "Closed", true), (closed.Title, closed.Trailing, closed.IsClosed));
        Assert.Equal(("Approval", "waiting", true, true), (approval.Trailing, approval.Glyph, approval.TrailingIsStrong, approval.IsProminent));
        Assert.Equal("Review", review.Trailing);
        Assert.Equal("Tidy the notes, in notes, Running, 4m", titled.AccessibleName);
        Assert.Equal("Fix the parser, in ag1, Needs your approval", approval.AccessibleName);
        Assert.Throws<ArgumentException>(() => titled.Update(Item("ses_9", "notes")));
    }

    [Fact]
    public void A_rows_age_moves_on_with_the_clock_and_says_so()
    {
        var row = new SessionRow(Item("ses_1", "notes") with { LastActivityUtc = Now.AddSeconds(-30) }, Now);
        var changed = new List<string?>();
        row.PropertyChanged += (_, args) => changed.Add(args.PropertyName);
        Assert.Equal("now", row.Trailing);

        row.Tick(Now.AddSeconds(10));
        Assert.Empty(changed);
        row.Tick(Now.AddMinutes(5));

        Assert.Equal("5m", row.Trailing);
        Assert.Equal([nameof(SessionRow.Trailing), nameof(SessionRow.AccessibleName)], changed);
        Assert.Equal(["now", "59m", "2h"], new[] { TimeSpan.FromSeconds(1), TimeSpan.FromMinutes(59), TimeSpan.FromMinutes(150) }.Select(ago => SessionRow.AgeOf(ago, Now)), StringComparer.Ordinal);
    }

    [Fact]
    public void A_group_says_its_count_and_takes_the_workspaces_name_once_the_Host_gives_it()
    {
        var grouped = new SessionGroups();
        grouped.Reconcile([Item("ses_1", string.Empty, workspaceId: "wsp_7")], Now);
        SessionGroup group = Assert.Single(grouped.Groups);
        var changed = new List<string?>();
        ((INotifyPropertyChanged)group).PropertyChanged += (_, args) => changed.Add(args.PropertyName);
        Assert.Equal(("wsp_7", "Workspace wsp_7, 1 session"), (group.Name, group.AccessibleName));

        grouped.Reconcile([Item("ses_1", "notes", workspaceId: "wsp_7"), Item("ses_2", "notes", workspaceId: "wsp_7")], Now);

        Assert.Same(group, Assert.Single(grouped.Groups));
        Assert.Equal(("notes", "2", "Workspace notes, 2 sessions"), (group.Name, group.CountText, group.AccessibleName));
        Assert.Contains(nameof(SessionGroup.Name), changed, StringComparer.Ordinal);
    }

    private static SessionItem Item(string id, string workspace, string workspaceId = "") =>
        new(id, workspaceId.Length > 0 ? workspaceId : "wsp_" + workspace, "active", Tainted: false, Mode: null, Run: "idle", WorkspaceName: workspace);

    /// <summary>Every change of the groups' structure: a group or a row added, removed, moved or replaced.</summary>
    private static List<string> Watch(SessionGroups grouped)
    {
        var changes = new List<string>();
        grouped.Groups.CollectionChanged += (_, args) => changes.Add("groups " + args.Action);
        foreach (SessionGroup group in grouped.Groups)
        {
            group.CollectionChanged += (_, args) => changes.Add(group.Name + " " + args.Action);
        }

        return changes;
    }
}
