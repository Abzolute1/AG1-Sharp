using Ag1.Domain.Errors;
using Ag1.Security.Windows.Grants;
using Ag1.Security.Windows.Tests.Support;
using Ag1.Testing.Manifest;

namespace Ag1.Security.Windows.Tests.Grants;

/// <summary>
/// The Host only checks the directory of the executables that run inside containers (design spec revision 19,
/// S-P3-32): the installation owns its entry for the toolchain capability, and a directory without it, a link, or
/// a directory reached through a link is refused with <c>AG1-CNT-005</c> and the command that adds the entry.
/// </summary>
public sealed class ContainedExecutablesTests : IDisposable
{
    private readonly string _container = TestManifest.CreateFolder("ag1s-contained-");
    private readonly string _readable;
    private readonly string _plain;

    public ContainedExecutablesTests()
    {
        _readable = Directory.CreateDirectory(Path.Combine(_container, "readable")).FullName;
        _plain = Directory.CreateDirectory(Path.Combine(_container, "plain")).FullName;
        TestManifest.Granting(_readable, [ContainedExecutables.Sid], DirectoryAcl.ReadSddl(_readable));
        DirectoryAcl.Grant(_readable, (ContainedExecutables.Sid, DirectoryAcl.ReadAndExecute));
    }

    public void Dispose()
    {
        DirectoryAcl.Remove(_readable, ContainedExecutables.Sid);
        TestManifest.Revoked(_readable, [ContainedExecutables.Sid]);

        // The framework's recursive delete fails on a junction without elevation; the junction itself goes first.
        string link = Path.Combine(_container, "contained");
        if (Directory.Exists(link))
        {
            Directory.Delete(link);
        }

        TestManifest.DeleteFolder(_container);
    }

    [Fact]
    public void A_directory_the_installation_made_readable_passes_and_is_left_as_it_was()
    {
        string before = DirectoryAcl.ReadSddl(_readable);

        ContainedExecutables.Verify(_readable);
        ContainedExecutables.Verify(_readable + @"\");

        Assert.Equal(before, DirectoryAcl.ReadSddl(_readable));
    }

    [Fact]
    public void A_directory_without_the_entry_is_refused_with_the_command_that_adds_it_and_is_not_changed()
    {
        string before = DirectoryAcl.ReadSddl(_plain);

        Ag1Exception refused = Assert.Throws<Ag1Exception>(() => ContainedExecutables.Verify(_plain));

        Assert.Equal(ErrorCodes.ContainmentSetupFailed, refused.Code);
        Assert.Contains(ContainedExecutables.GrantCommand(_plain), refused.Message, StringComparison.Ordinal);
        Assert.Equal(before, DirectoryAcl.ReadSddl(_plain));
        Assert.False(DirectoryAcl.HasEntry(_plain, ContainedExecutables.Sid));
    }

    [Fact]
    public void A_link_to_a_readable_directory_and_a_path_through_one_are_refused()
    {
        string link = Path.Combine(_container, "contained");
        TestWorkspace.CreateJunction(link, _readable);
        Directory.CreateDirectory(Path.Combine(_readable, "inner"));

        Ag1Exception direct = Assert.Throws<Ag1Exception>(() => ContainedExecutables.Verify(link));
        Ag1Exception through = Assert.Throws<Ag1Exception>(() => ContainedExecutables.Verify(Path.Combine(link, "inner")));

        Assert.Equal(ErrorCodes.ContainmentSetupFailed, direct.Code);
        Assert.Equal(ErrorCodes.ContainmentSetupFailed, through.Code);
        Assert.Contains("link", direct.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void A_directory_that_does_not_exist_is_refused()
    {
        Ag1Exception refused = Assert.Throws<Ag1Exception>(() => ContainedExecutables.Verify(Path.Combine(_container, "missing")));

        Assert.Equal(ErrorCodes.ContainmentSetupFailed, refused.Code);
    }
}
