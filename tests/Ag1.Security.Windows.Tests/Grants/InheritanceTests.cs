using System.Security.AccessControl;
using Ag1.Domain.Containment;
using Ag1.Domain.Ports;
using Ag1.Security.Windows.Grants;
using Ag1.Security.Windows.Paths;
using Ag1.Security.Windows.Profiles;
using Ag1.Security.Windows.Tests.Support;
using Ag1.Testing.Containment;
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

    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public async Task A_grant_under_a_legacy_parent_restores_existing_children(bool rootMarked, bool childMarked)
    {
        CancellationToken token = TestContext.Current.CancellationToken;
        await using ContainmentFixture fixture = await ContainmentFixture.CreateAsync();
        string parent = fixture.NewDirectory("legacy-parent");
        SetMarker(parent, marked: false);
        string root = Directory.CreateDirectory(Path.Combine(parent, "workspace")).FullName;
        SetMarker(root, rootMarked);
        string child = Directory.CreateDirectory(Path.Combine(root, "inside")).FullName;
        SetMarker(child, childMarked);
        string before = DirectoryAcl.ReadSddl(root);
        string childBefore = DirectoryAcl.ReadSddl(child);

        WorkspaceGrant grant = await fixture.Store.GrantAsync(root, token);
        Assert.Contains(grant.WriteSid, DirectoryAcl.ReadSddl(child), StringComparison.Ordinal);
        await fixture.Store.RevokeAsync(grant.WorkspaceId, token);

        Assert.DoesNotContain(grant.WriteSid, DirectoryAcl.ReadSddl(child), StringComparison.Ordinal);
        Assert.DoesNotContain(grant.ReadSid, DirectoryAcl.ReadSddl(child), StringComparison.Ordinal);
        Assert.Equal(before, DirectoryAcl.ReadSddl(root), StringComparer.Ordinal);
        Assert.Equal(childBefore, DirectoryAcl.ReadSddl(child), StringComparer.Ordinal);
    }

    [Fact]
    public async Task A_new_store_restores_legacy_files_and_renamed_children_without_replaying_unrelated_access_changes()
    {
        CancellationToken token = TestContext.Current.CancellationToken;
        await using ContainmentFixture fixture = await ContainmentFixture.CreateAsync();
        string root = fixture.NewDirectory("workspace");
        SetMarker(root, marked: false);
        string legacy = Directory.CreateDirectory(Path.Combine(root, "old")).FullName;
        SetMarker(legacy, marked: false);
        string changed = Directory.CreateDirectory(Path.Combine(root, "changed")).FullName;
        SetMarker(changed, marked: false);
        string nested = Directory.CreateDirectory(Path.Combine(legacy, "inside")).FullName;
        string file = Path.Combine(nested, "example.txt");
        await File.WriteAllTextAsync(file, "sample", token);
        SetMarker(file, marked: false);
        string before = DirectoryAcl.ReadSddl(legacy);
        string nestedBefore = DirectoryAcl.ReadSddl(nested);
        string fileBefore = FileSddl(file);

        WorkspaceGrant grant = await fixture.Store.GrantAsync(root, token);
        string inventory = InheritanceInventory.RecordPath(fixture.Options.DataRoot, grant);
        Assert.True(File.Exists(inventory));
        string renamed = Path.Combine(root, "new");
        Directory.Move(legacy, renamed);
        string independent = CapabilitySids.Derive(CapabilityNames.Toolchain);
        DirectoryAcl.Grant(changed, (independent, DirectoryAcl.Read));
        var reopened = new AclWorkspaceGrantStore(fixture.Options, fixture.Record, fixture.Launcher, fixture.Journal.Ids);
        var tracked = new ManifestGrantStore(reopened, fixture.Containers);
        await tracked.RevokeAsync(grant.WorkspaceId, token);

        Assert.True(DirectoryAcl.HasEntry(changed, independent));
        Assert.False(DirectoryAcl.HasEntry(changed, grant.WriteSid));
        Assert.False(DirectoryAcl.HasEntry(changed, grant.ReadSid));
        Assert.Equal(before, DirectoryAcl.ReadSddl(renamed), StringComparer.Ordinal);
        string inside = Path.Combine(renamed, "inside");
        Assert.Equal(nestedBefore, DirectoryAcl.ReadSddl(inside), StringComparer.Ordinal);
        Assert.Equal(fileBefore, FileSddl(Path.Combine(inside, "example.txt")), StringComparer.Ordinal);
        Assert.False(File.Exists(inventory));
    }

    [Fact]
    public async Task A_different_folder_at_the_former_path_keeps_its_permissions()
    {
        await using ContainmentFixture fixture = await ContainmentFixture.CreateAsync();
        string path = fixture.NewDirectory("workspace");
        SetMarker(path, marked: false);
        string original = DirectoryAcl.ReadSddl(path);
        (ulong VolumeSerial, UInt128 FileId) identity;
        using (SafeFileHandle handle = NtFile.OpenDirectoryByPath(path))
        {
            identity = NtFile.Identity(handle);
        }

        Directory.Move(path, path + "-moved");
        Directory.CreateDirectory(path);
        SetMarker(path, marked: true);
        string replacement = DirectoryAcl.ReadSddl(path);
        Assert.NotEqual(original, replacement, StringComparer.Ordinal);
        ObjectAcl.RestoreInheritanceMark(path, original, identity);
        Assert.Equal(replacement, DirectoryAcl.ReadSddl(path), StringComparer.Ordinal);
    }

    private static string FileSddl(string file) =>
        new FileInfo(file).GetAccessControl().GetSecurityDescriptorSddlForm(AccessControlSections.Owner | AccessControlSections.Group | AccessControlSections.Access);

    private static void SetMarker(string path, bool marked)
    {
        using SafeFileHandle handle = ObjectAcl.OpenToChange(path);
        RawSecurityDescriptor descriptor = ObjectAcl.Read(handle, path);
        ControlFlags flags = descriptor.ControlFlags & ~(ControlFlags.DiscretionaryAclAutoInherited | ControlFlags.DiscretionaryAclAutoInheritRequired);
        descriptor.SetFlags(marked ? flags | ControlFlags.DiscretionaryAclAutoInherited : flags);
        ObjectAcl.Write(handle, path, descriptor);
    }
}
