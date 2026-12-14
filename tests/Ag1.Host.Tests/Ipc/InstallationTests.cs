using Ag1.Domain.Errors;
using Ag1.Host.Tests.Support;
using Ag1.Security.Windows.Grants;
using Ag1.Testing.Manifest;

namespace Ag1.Host.Tests.Ipc;

/// <summary>
/// The Host never changes an access list on its own (design spec revision 19, S-P3-32): an installation whose
/// <c>contained\</c> directory containers cannot read makes the Host refuse to start with <c>AG1-CNT-005</c> and
/// the command that adds the entry, before it creates anything, and the directory stays as it was.
/// </summary>
public sealed class InstallationTests
{
    [Fact]
    public async Task A_Host_whose_contained_directory_containers_cannot_read_refuses_to_start_and_changes_nothing()
    {
        string installation = TestManifest.CreateFolder("ag1s-install-");
        try
        {
            string contained = Directory.CreateDirectory(Path.Combine(installation, "contained")).FullName;
            File.WriteAllBytes(Path.Combine(contained, "ag1s-toolhost.exe"), []);
            File.WriteAllBytes(Path.Combine(contained, "ag1s-probe.exe"), []);
            string before = DirectoryAcl.ReadSddl(contained);
            var options = new HostOptions(Path.Combine(installation, "data"), $"ag1s-test-{Environment.ProcessId}-install", installation, contained, Offline: true, "test-host") { Containers = Ag1.Testing.Containment.NoContainers.Instance };

            Ag1Exception refused = await Assert.ThrowsAsync<Ag1Exception>(() => HostRuntime.StartAsync(options, new FixedVerifier(), TimeProvider.System, TestContext.Current.CancellationToken));

            Assert.Equal(ErrorCodes.ContainmentSetupFailed, refused.Code);
            Assert.Contains(ContainedExecutables.GrantCommand(contained), refused.Message, StringComparison.Ordinal);
            Assert.Equal(before, DirectoryAcl.ReadSddl(contained));
            Assert.False(Directory.Exists(options.DataDirectory));
        }
        finally
        {
            TestManifest.DeleteFolder(installation);
        }
    }
}
