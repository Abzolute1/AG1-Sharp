using Ag1.Domain.Containment;
using Ag1.Domain.Errors;
using Ag1.Security.Windows.Grants;
using Ag1.Security.Windows.Profiles;
using Ag1.Security.Windows.Tests.Support;

namespace Ag1.Security.Windows.Tests.Grants;

/// <summary>
/// Design spec P2.4 contract 5: a toolchain directory outside every workspace becomes readable and executable,
/// never writable, to every tier, and a revoke restores its descriptor.
/// </summary>
public sealed class ToolchainTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task A_granted_toolchain_is_found_by_name_runs_in_every_tier_and_cannot_be_written()
    {
        await using ContainmentFixture fixture = await ContainmentFixture.CreateAsync();
        WorkspaceGrant workspace = await fixture.GrantWorkspaceAsync();
        string tools = fixture.NewDirectory("tools");
        string tool = Path.Combine(tools, "my-tool.exe");
        File.Copy(ProbeToolchain.ProbePath, tool);
        string before = DirectoryAcl.ReadSddl(tools);

        ContainmentException notYet = await Assert.ThrowsAsync<ContainmentException>(
            async () => await fixture.RunAsync(ContainmentFixture.Request(workspace, ContainmentTier.ReadOnly, fixture.NewSession(), "my-tool.exe", "env")));
        ToolchainGrant grant = await fixture.Store.GrantToolchainAsync(workspace.WorkspaceId, tools, Ct);
        RunResult readOnly = await fixture.RunAsync(ContainmentFixture.Request(workspace, ContainmentTier.ReadOnly, fixture.NewSession(), "my-tool", "check-grant", "--file", tool));
        RunResult write = await fixture.RunAsync(ContainmentFixture.Request(workspace, ContainmentTier.Write, fixture.NewSession(), "my-tool.exe", "check-grant", "--file", tool));

        Assert.Equal(ErrorCodes.ExecutableNotFound, notYet.Code);
        Assert.Equal(new ToolchainGrant(workspace.WorkspaceId, tools, CapabilitySids.Derive(CapabilityNames.Toolchain), before), grant);
        Assert.Equal(AclWorkspaceGrantStore.ReadOnlyResult, readOnly.Exit.ExitCode);
        Assert.Equal(AclWorkspaceGrantStore.ReadOnlyResult, write.Exit.ExitCode);
        Assert.Equal(tool, readOnly.Receipt.ExecutablePath, StringComparer.OrdinalIgnoreCase);
        Assert.Equal([grant], await fixture.Store.ListToolchainsAsync(Ct));
        Assert.Equal(["my-tool.exe"], TestWorkspace.NamesIn(tools));
    }

    [Fact]
    public async Task A_revoked_toolchain_has_its_descriptor_back_and_is_no_longer_found()
    {
        await using ContainmentFixture fixture = await ContainmentFixture.CreateAsync();
        WorkspaceGrant workspace = await fixture.GrantWorkspaceAsync();
        string tools = fixture.NewDirectory("tools");
        File.Copy(ProbeToolchain.ProbePath, Path.Combine(tools, "my-tool.exe"));
        string before = DirectoryAcl.ReadSddl(tools);
        await fixture.Store.GrantToolchainAsync(workspace.WorkspaceId, tools, Ct);

        await fixture.Store.RevokeToolchainAsync(tools + @"\", Ct);

        Assert.Equal(before, DirectoryAcl.ReadSddl(tools), StringComparer.Ordinal);
        Assert.Empty(await fixture.Store.ListToolchainsAsync(Ct));
        ContainmentException gone = await Assert.ThrowsAsync<ContainmentException>(
            async () => await fixture.RunAsync(ContainmentFixture.Request(workspace, ContainmentTier.ReadOnly, fixture.NewSession(), "my-tool.exe", "env")));
        ContainmentException again = await Assert.ThrowsAsync<ContainmentException>(async () => await fixture.Store.RevokeToolchainAsync(tools, Ct));
        Assert.Equal(ErrorCodes.ExecutableNotFound, gone.Code);
        Assert.Equal(ErrorCodes.GrantNotFound, again.Code);

        // The directory can be granted again once the first grant is gone.
        await fixture.Store.GrantToolchainAsync(workspace.WorkspaceId, tools, Ct);
        Assert.Single(await fixture.Store.ListToolchainsAsync(Ct));
    }

    [Fact]
    public async Task A_toolchain_can_be_granted_before_any_workspace_exists_and_outlives_the_workspace_it_was_requested_for()
    {
        await using ContainmentFixture fixture = await ContainmentFixture.CreateAsync();
        string tools = fixture.NewDirectory("tools");
        File.Copy(ProbeToolchain.ProbePath, Path.Combine(tools, "my-tool.exe"));

        await fixture.Store.GrantToolchainAsync(new Domain.Ids.WorkspaceId(77), tools, Ct);
        WorkspaceGrant first = await fixture.GrantWorkspaceAsync("first");
        await fixture.Store.RevokeAsync(first.WorkspaceId, Ct);
        WorkspaceGrant second = await fixture.GrantWorkspaceAsync("second");
        RunResult run = await fixture.RunAsync(ContainmentFixture.Request(second, ContainmentTier.ReadOnly, fixture.NewSession(), "my-tool.exe", "handles"));

        Assert.Equal(0, run.Exit.ExitCode);
        Assert.Single(await fixture.Store.ListToolchainsAsync(Ct));
    }
}
