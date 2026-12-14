using Ag1.Contracts.Ipc;
using Ag1.Domain.Containment;
using Ag1.Host.Tests.Support;

namespace Ag1.Host.Tests.Ipc;

/// <summary>
/// <c>workspace.list</c>'s toolchains (plan revision 85, design notes C30): the directories granted read-only to
/// every tier, from the journal's active toolchain grants, and gone once revoked.
/// </summary>
public sealed class WorkspaceListTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task The_list_names_the_granted_toolchains_and_none_once_they_are_revoked()
    {
        await using HostBench bench = await HostBench.StartAsync();
        WorkspaceGrant workspace = await bench.GrantAsync(bench.NewDirectory());
        TestClient automation = await bench.ConnectAsync(IpcProtocol.AutomationRole);
        Assert.Null((await automation.CallAsync<EmptyBody, WorkspaceListBody>(UiMethods.WorkspaceList, new EmptyBody())).Toolchains);
        string toolchain = Directory.CreateDirectory(Path.Combine(Path.GetDirectoryName(Path.TrimEndingDirectorySeparator(workspace.RootPath))!, "toolchain")).FullName;

        ToolchainGrant granted = await bench.Grants.GrantToolchainAsync(workspace.WorkspaceId, toolchain, Ct);
        WorkspaceListBody listed = await automation.CallAsync<EmptyBody, WorkspaceListBody>(UiMethods.WorkspaceList, new EmptyBody());
        await bench.Grants.RevokeToolchainAsync(granted.Path, Ct);
        WorkspaceListBody after = await automation.CallAsync<EmptyBody, WorkspaceListBody>(UiMethods.WorkspaceList, new EmptyBody());

        Assert.Equal([granted.Path], listed.Toolchains!);
        Assert.Single(listed.Workspaces);
        Assert.Null(after.Toolchains);
    }
}
