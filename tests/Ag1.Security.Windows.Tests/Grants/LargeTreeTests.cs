using System.Globalization;
using Ag1.Domain.Containment;
using Ag1.Domain.Ports;
using Ag1.Security.Windows.Grants;
using Ag1.Security.Windows.Tests.Support;

namespace Ag1.Security.Windows.Tests.Grants;

/// <summary>
/// Design spec P2.9 and P2.12: propagation over a large tree is measured, and a grant over ten thousand files
/// is as exact as one over an empty directory.
/// </summary>
public sealed class LargeTreeTests
{
    private const int Directories = 100;
    private const int FilesPerDirectory = 100;

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task A_tree_of_ten_thousand_files_is_granted_and_revoked_exactly()
    {
        await using ContainmentFixture fixture = await ContainmentFixture.CreateAsync();
        string root = fixture.NewDirectory("workspace");
        for (int directory = 0; directory < Directories; directory++)
        {
            string path = Directory.CreateDirectory(Path.Combine(root, $"d{directory:D3}")).FullName;
            for (int file = 0; file < FilesPerDirectory; file++)
            {
                await File.WriteAllBytesAsync(Path.Combine(path, $"f{file:D3}.txt"), [], Ct);
            }
        }

        string first = Path.Combine(root, "d000", "f000.txt");
        string last = Path.Combine(root, "d099", "f099.txt");
        string firstBefore = Sddl(first);
        string lastBefore = Sddl(last);
        string rootBefore = DirectoryAcl.ReadSddl(root);

        long grantStarted = TimeProvider.System.GetTimestamp();
        WorkspaceGrant grant = await fixture.Store.GrantAsync(root, Ct);
        TimeSpan granting = TimeProvider.System.GetElapsedTime(grantStarted);
        string firstGranted = Sddl(first);
        string lastGranted = Sddl(last);
        long revokeStarted = TimeProvider.System.GetTimestamp();
        await fixture.Store.RevokeAsync(grant.WorkspaceId, Ct);
        TimeSpan revoking = TimeProvider.System.GetElapsedTime(revokeStarted);

        Assert.Contains(grant.ReadSid, firstGranted, StringComparison.Ordinal);
        Assert.Contains(grant.WriteSid, lastGranted, StringComparison.Ordinal);
        Assert.Equal(rootBefore, DirectoryAcl.ReadSddl(root), StringComparer.Ordinal);
        Assert.Equal(firstBefore, Sddl(first), StringComparer.Ordinal);
        Assert.Equal(lastBefore, Sddl(last), StringComparer.Ordinal);
        Assert.Equal(Directories, Directory.GetDirectories(root).Length);
        Record((long)granting.TotalMilliseconds, (long)revoking.TotalMilliseconds);
    }

    /// <summary>Writes the measurement where the gate report and the exit report read it (design spec P2.12).</summary>
    private static void Record(long grantMilliseconds, long revokeMilliseconds)
    {
        string directory = Path.Combine(Ag1.Testing.RepositoryPaths.Root, "artifacts", "perf");
        Directory.CreateDirectory(directory);
        string measured = string.Create(
            CultureInfo.InvariantCulture,
            $"grant_tree_entries={Directories * (FilesPerDirectory + 1)}\ngrant_tree_ms={grantMilliseconds}\nrevoke_tree_ms={revokeMilliseconds}\n");
        File.WriteAllText(Path.Combine(directory, "P2-grants.txt"), measured);
        TestContext.Current.TestOutputHelper?.WriteLine(measured);
    }

    private static string Sddl(string file) =>
        new FileInfo(file).GetAccessControl().GetSecurityDescriptorSddlForm(
            System.Security.AccessControl.AccessControlSections.Owner | System.Security.AccessControl.AccessControlSections.Group | System.Security.AccessControl.AccessControlSections.Access);
}
