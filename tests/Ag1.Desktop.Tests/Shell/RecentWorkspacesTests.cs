using Ag1.Desktop.Presentation.Shell;
using Ag1.Domain.Ids;

namespace Ag1.Desktop.Tests.Shell;

/// <summary>
/// The jump list's workspaces and the argument that opens one (P6.4 contract 7; plan revision 94, C38): the five workspaces
/// active latest, named as the sidebar names them; only <c>--workspace &lt;id&gt;</c> with an id the Host formats is read; a
/// workspace opens its latest session that is not closed, else its latest.
/// </summary>
public sealed class RecentWorkspacesTests
{
    private static readonly DateTimeOffset Noon = new(2026, 11, 25, 12, 0, 0, TimeSpan.Zero);

    [Fact]
    public void The_list_holds_the_five_workspaces_active_latest_named_as_the_sidebar_names_them()
    {
        SessionItem[] sessions =
        [
            .. Enumerable.Range(1, 6).Select(static index => Item("s" + index, "w" + index, minutes: index, name: "Workspace " + index)),
            Item("s7", "w1", minutes: 10, name: "Workspace 1", state: "closed"),
            Item("s8", "w9", minutes: 7, name: string.Empty),
        ];

        IReadOnlyList<(string WorkspaceId, string Name)> listed = RecentWorkspaces.Of(sessions);

        Assert.Equal(["w1", "w9", "w6", "w5", "w4"], listed.Select(static workspace => workspace.WorkspaceId), StringComparer.Ordinal);
        Assert.Equal(("Workspace 1", "w9"), (listed[0].Name, listed[1].Name));
    }

    [Fact]
    public void Only_the_workspace_argument_with_a_well_formed_id_is_read()
    {
        string id = TypedId.Format(new WorkspaceId(0x77));

        Assert.Equal(id, RecentWorkspaces.Requested(["ag1s-desktop.exe", "--other", "x", RecentWorkspaces.Argument, id]));
        Assert.Null(RecentWorkspaces.Requested([RecentWorkspaces.Argument, "C:\\work"]));
        Assert.Null(RecentWorkspaces.Requested([RecentWorkspaces.Argument]));
        Assert.Null(RecentWorkspaces.Requested(["--Workspace", id]));
        Assert.Null(RecentWorkspaces.Requested([]));
    }

    [Fact]
    public void A_workspace_opens_its_latest_open_session_else_its_latest()
    {
        SessionItem[] sessions = [Item("old", "w1", minutes: 1), Item("closed", "w1", minutes: 9, state: "closed"), Item("new", "w1", minutes: 5), Item("other", "w2", minutes: 20)];

        Assert.Equal("new", RecentWorkspaces.LatestSessionOf(sessions, "w1")?.SessionId);
        Assert.Equal("closed", RecentWorkspaces.LatestSessionOf([Item("closed", "w1", minutes: 9, state: "closed")], "w1")?.SessionId);
        Assert.Null(RecentWorkspaces.LatestSessionOf(sessions, "w3"));
    }

    private static SessionItem Item(string id, string workspace, int minutes, string name = "", string state = "active") =>
        new(id, workspace, state, Tainted: false, Mode: null, "idle", name, LastActivityUtc: Noon.AddMinutes(minutes));
}
