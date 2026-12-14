using System.Security.AccessControl;
using System.Security.Principal;
using Ag1.Cli.Setup;
using Ag1.Domain.Containment;
using Ag1.Security.Windows.Grants;

namespace Ag1.Cli.Tests.Setup;

/// <summary>
/// The installation's entry on <c>contained\</c> (S-P3-32; plan revision 130, design notes H9): the client
/// derives the same capability SID as the Host checks, and the entry it adds is the one the Host's check accepts.
/// </summary>
public sealed class ContainedAccessTests : IDisposable
{
    private readonly string _directory = Directory.CreateTempSubdirectory("ag1s-contained-").FullName;

    [Fact]
    public void The_client_derives_the_toolchain_capability_the_host_checks()
    {
        Assert.Equal(CapabilityNames.Toolchain, ContainedAccess.ToolchainCapability);
        Assert.Equal(ContainedExecutables.Sid, ContainedAccess.ToolchainSid());
    }

    [Fact]
    public void The_entry_it_adds_is_read_and_execute_inherited_by_everything_below()
    {
        ContainedAccess.Allow(_directory);

        var identity = new SecurityIdentifier(ContainedExecutables.Sid);
        FileSystemAccessRule rule = Assert.Single(
            new DirectoryInfo(_directory).GetAccessControl(AccessControlSections.Access).GetAccessRules(includeExplicit: true, includeInherited: false, typeof(SecurityIdentifier)).Cast<FileSystemAccessRule>(),
            rule => rule.IdentityReference == identity);
        Assert.Equal(AccessControlType.Allow, rule.AccessControlType);
        Assert.Equal(FileSystemRights.ReadAndExecute, rule.FileSystemRights & FileSystemRights.ReadAndExecute);
        Assert.Equal(InheritanceFlags.ContainerInherit | InheritanceFlags.ObjectInherit, rule.InheritanceFlags);
    }

    [Fact]
    public void The_entry_made_on_a_staged_copy_stays_when_the_copy_is_renamed_into_place()
    {
        // Setup adds the entry to its staging folder and then renames that folder to the installation's: the entry must go with it.
        string staged = Directory.CreateDirectory(Path.Combine(_directory, "AG1Sharp.setup-staging.ag1s", "contained")).FullName;
        ContainedAccess.Allow(staged);
        string placed = Path.Combine(_directory, "AG1Sharp");
        Directory.Move(Path.GetDirectoryName(staged)!, placed);

        var identity = new SecurityIdentifier(ContainedExecutables.Sid);
        Assert.Single(
            new DirectoryInfo(Path.Combine(placed, "contained")).GetAccessControl(AccessControlSections.Access).GetAccessRules(includeExplicit: true, includeInherited: false, typeof(SecurityIdentifier)).Cast<FileSystemAccessRule>(),
            rule => rule.IdentityReference == identity);
    }

    public void Dispose() => Directory.Delete(_directory, recursive: true);
}
