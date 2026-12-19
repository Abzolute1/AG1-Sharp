using System.Security.AccessControl;
using Ag1.Domain.Containment;
using Ag1.Domain.Ports;
using Ag1.Security.Windows.Grants;
using Ag1.Security.Windows.Profiles;
using Ag1.Security.Windows.Tests.Support;
using Microsoft.Win32.SafeHandles;

namespace Ag1.Security.Windows.Tests.Grants;

public sealed class InheritanceTests
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Revoke_restores_a_workspace_with_or_without_the_auto_inherited_mark(bool marked)
    {
        CancellationToken token = TestContext.Current.CancellationToken;
        await using ContainmentFixture fixture = await ContainmentFixture.CreateAsync();
        string root = fixture.NewDirectory("workspace");
        SetMarker(root, marked);
        string before = DirectoryAcl.ReadSddl(root);
        Assert.Equal(marked, new RawSecurityDescriptor(before).ControlFlags.HasFlag(ControlFlags.DiscretionaryAclAutoInherited));
        string child = Directory.CreateDirectory(Path.Combine(root, "inside")).FullName;

        WorkspaceGrant grant = await fixture.Store.GrantAsync(root, token);
        Assert.Contains(grant.WriteSid, DirectoryAcl.ReadSddl(child), StringComparison.Ordinal);
        await fixture.Store.RevokeAsync(grant.WorkspaceId, token);

        Assert.DoesNotContain(grant.WriteSid, DirectoryAcl.ReadSddl(child), StringComparison.Ordinal);
        Assert.DoesNotContain(grant.ReadSid, DirectoryAcl.ReadSddl(child), StringComparison.Ordinal);
        Assert.Equal(before, DirectoryAcl.ReadSddl(root), StringComparer.Ordinal);
    }

    [Fact]
    public async Task A_toolchain_also_gets_its_unmarked_descriptor_back()
    {
        CancellationToken token = TestContext.Current.CancellationToken;
        await using ContainmentFixture fixture = await ContainmentFixture.CreateAsync();
        WorkspaceGrant workspace = await fixture.GrantWorkspaceAsync();
        string tools = fixture.NewDirectory("tools");
        File.Copy(ProbeToolchain.ProbePath, Path.Combine(tools, "my-tool.exe"));
        SetMarker(tools, marked: false);
        string before = DirectoryAcl.ReadSddl(tools);

        await fixture.Store.GrantToolchainAsync(workspace.WorkspaceId, tools, token);
        await fixture.Store.RevokeToolchainAsync(tools, token);

        Assert.Equal(before, DirectoryAcl.ReadSddl(tools), StringComparer.Ordinal);
    }

    [Fact]
    public async Task A_later_permission_change_survives_revoke_including_its_own_inheritance_mark()
    {
        CancellationToken token = TestContext.Current.CancellationToken;
        await using ContainmentFixture fixture = await ContainmentFixture.CreateAsync();
        string root = fixture.NewDirectory("workspace");
        SetMarker(root, marked: false);
        WorkspaceGrant grant = await fixture.Store.GrantAsync(root, token);

        string independent = CapabilitySids.Derive(CapabilityNames.Toolchain);
        DirectoryAcl.Grant(root, (independent, DirectoryAcl.Read));
        await fixture.Store.RevokeAsync(grant.WorkspaceId, token);

        Assert.True(DirectoryAcl.HasEntry(root, independent));
        Assert.False(DirectoryAcl.HasEntry(root, grant.ReadSid));
        Assert.False(DirectoryAcl.HasEntry(root, grant.WriteSid));
        string after = DirectoryAcl.ReadSddl(root);
        Assert.True(new RawSecurityDescriptor(after).ControlFlags.HasFlag(ControlFlags.DiscretionaryAclAutoInherited));
        ObjectAcl.RestoreInheritanceMark(root, grant.PreGrantSddl);
        Assert.Equal(after, DirectoryAcl.ReadSddl(root), StringComparer.Ordinal);
    }

    private static void SetMarker(string path, bool marked)
    {
        using SafeFileHandle handle = ObjectAcl.OpenToChange(path);
        RawSecurityDescriptor descriptor = ObjectAcl.Read(handle, path);
        ControlFlags flags = descriptor.ControlFlags & ~(ControlFlags.DiscretionaryAclAutoInherited | ControlFlags.DiscretionaryAclAutoInheritRequired);
        descriptor.SetFlags(marked ? flags | ControlFlags.DiscretionaryAclAutoInherited : flags);
        ObjectAcl.Write(handle, path, descriptor);
    }
}
