using Ag1.Contracts.Ipc;
using Ag1.Desktop.Presentation.Shell;
using Ag1.Desktop.Presentation.TaskPane;
using Ag1.Desktop.Tests.Support;
using Ag1.Domain.Ids;

namespace Ag1.Desktop.Tests.TaskPane;

/// <summary>
/// The right panel's branch line (2026-12-03) comes from the Host's <c>session.list</c> (<c>Repository</c>, <c>Branch</c>), never from the
/// desktop reading the folder itself: a repository's branch, a repository with none checked out said in words, and no line at all for a
/// folder that is no repository, whatever lies in it. The sessions are test data from a scripted Host.
/// </summary>
public sealed class BranchLineTests
{
    private static readonly WorkspaceId Folder = WorkspaceId.Parse("wsp_00000000000000000000000000000001");

    [Fact]
    public async Task The_branch_line_is_the_Hosts_and_there_is_none_for_a_folder_that_is_no_repository()
    {
        // A folder whose own files look like a checkout: the Host says it is none, and so does the panel.
        DirectoryInfo folder = Directory.CreateTempSubdirectory("ag1s-branch-");
        try
        {
            Directory.CreateDirectory(Path.Combine(folder.FullName, ".git"));
            await File.WriteAllTextAsync(Path.Combine(folder.FullName, ".git", "HEAD"), "ref: refs/heads/feature\n", TestContext.Current.CancellationToken);
            SessionId onMain = SessionId.Parse("ses_00000000000000000000000000000001");
            SessionId detached = SessionId.Parse("ses_00000000000000000000000000000002");
            SessionId plain = SessionId.Parse("ses_00000000000000000000000000000003");
            await using ScriptedConnection host = await ScriptedConnection.OpenAsync(script => script
                .Answer(UiMethods.WorkspaceList, new WorkspaceListBody([new WorkspaceInfoBody(Folder, folder.FullName)]))
                .Answer(UiMethods.SessionList, new SessionListBody(
                [
                    new SessionInfoBody(onMain, Folder, "active", false, Repository: true, Branch: "main"),
                    new SessionInfoBody(detached, Folder, "active", false, Repository: true),
                    new SessionInfoBody(plain, Folder, "active", false),
                ])));

            IReadOnlyList<SessionItem> sessions = await HostReads.SessionsAsync(host.Connection, TestContext.Current.CancellationToken);

            Assert.Equal(["main", SessionLabels.NoBranch, string.Empty], sessions.Select(Branch), StringComparer.Ordinal);
        }
        finally
        {
            folder.Delete(recursive: true);
        }
    }

    private static string Branch(SessionItem session)
    {
        var overview = new SessionOverview();
        overview.Show(session, [], inUse: null, policyMode: string.Empty, task: null, lastContext: null);
        return overview.Branch;
    }
}
