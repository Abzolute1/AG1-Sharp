using Ag1.Contracts.Ipc;
using Ag1.Desktop.Presentation.Shell;
using Ag1.Desktop.Tests.Support;
using Ag1.Host.Tests.Support;

namespace Ag1.Desktop.Tests.Shell;

/// <summary>
/// Starting a session from the desktop, and the workspace names the views show (plan revision 73, C16), against a real
/// Host: the desktop lists the granted workspaces, starts a session in one and selects it; with none granted it says how
/// to grant one; a session is named by its workspace's directory, and a closed one says it takes no prompt.
/// </summary>
public sealed class NewSessionTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task A_new_session_starts_in_a_granted_workspace_and_is_selected_under_its_workspaces_name()
    {
        await using HostBench bench = await HostBench.StartAsync();
        string root = bench.NewDirectory("notes-app");
        await (await bench.ConnectAsync()).GrantAsync(root);
        await using var shell = new ShellViewModel(new BenchConnector(bench.Options.PipeName), new InlineUi(), "test-desktop");
        await shell.ConnectAsync(startHost: false, Ct);

        IReadOnlyList<WorkspaceItem> workspaces = await shell.WorkspacesAsync(Ct);
        await shell.NewSessionAsync(Assert.Single(workspaces).WorkspaceId, Ct);

        Assert.Equal(("notes-app", root), (workspaces[0].Name, workspaces[0].RootPath));
        SessionItem created = Assert.Single(shell.Sessions);
        Assert.Same(created, shell.SelectedSession);
        Assert.Equal(("notes-app", "active", false), (created.DisplayName, created.State, created.IsClosed));
        Assert.NotNull(shell.Conversation);
        Assert.Null(shell.Notice);
    }

    [Fact]
    public async Task With_no_workspace_granted_the_shell_says_new_session_grants_its_own_folder()
    {
        await using HostBench bench = await HostBench.StartAsync();
        await using var shell = new ShellViewModel(new BenchConnector(bench.Options.PipeName), new InlineUi(), "test-desktop");
        await shell.ConnectAsync(startHost: false, Ct);

        IReadOnlyList<WorkspaceItem> workspaces = await shell.WorkspacesAsync(Ct);

        Assert.Empty(workspaces);
        // Plan revision 135: New session grants the AG1 Sharp folder of the user's profile, asked about once.
        Assert.Contains("New session asks you to grant the AG1 Sharp folder", shell.Notice, StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_closed_session_is_listed_as_closed_and_named_by_its_workspace()
    {
        await using HostBench bench = await HostBench.StartAsync();
        TestClient owner = await bench.ConnectAsync();
        WorkspaceInfoBody workspace = await owner.GrantAsync(bench.NewDirectory("closed-one"));
        SessionInfoBody session = await owner.CreateSessionAsync(workspace.WorkspaceId, HostBench.Script());
        await owner.CallAsync<SessionRefBody, EmptyBody>(UiMethods.SessionClose, new SessionRefBody(session.SessionId));
        await using var shell = new ShellViewModel(new BenchConnector(bench.Options.PipeName), new InlineUi(), "test-desktop");

        await shell.ConnectAsync(startHost: false, Ct);

        SessionItem listed = Assert.Single(shell.Sessions);
        Assert.Equal(("closed-one", true, "closed"), (listed.DisplayName, listed.IsClosed, listed.RunLabel));
    }

    [Fact]
    public void A_workspace_is_named_by_its_directory_and_a_session_without_one_by_its_short_id()
    {
        Assert.Equal("app", new WorkspaceItem("wsp_a", @"C:\work\app\").Name);
        Assert.Equal(@"C:\", new WorkspaceItem("wsp_b", @"C:\").Name);
        Assert.Equal("sidebar.new-session.wsp_a", new WorkspaceItem("wsp_a", @"C:\work\app").MenuId);
        Assert.Equal("ses_…12345678", new SessionItem("ses_0000000012345678", "wsp_a", "active", false, null, "idle").DisplayName);
    }
}
