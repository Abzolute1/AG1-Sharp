using System.Security.AccessControl;
using Ag1.Domain.Containment;
using Ag1.Domain.Ports;
using Ag1.Security.Windows.Grants;
using Ag1.Security.Windows.Tests.Launcher;
using Ag1.Security.Windows.Tests.Support;
using Ag1.Testing.Manifest;

namespace Ag1.Security.Windows.Tests.Grants;

/// <summary>
/// Audit 2026-12-02, W: the folders above a workspace that the user owns get one traverse entry each, held as long as any grant
/// needs it; with them and the system's isolated-application capabilities, a container reads the attributes of every folder
/// above its workspace (what Node's <c>lstat</c>, git and <c>cmd</c>'s <c>cd</c> ask), and without them it does not.
/// </summary>
[Collection(UserSessionObjects.Name)]
public sealed class TraverseTests
{
    private static readonly string Cmd = Path.Combine(Environment.SystemDirectory, "cmd.exe");

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task A_folder_above_two_workspaces_keeps_its_entry_until_the_second_is_revoked()
    {
        await using ContainmentFixture fixture = await ContainmentFixture.CreateAsync();
        string shared = fixture.NewDirectory("projects");
        string first = Directory.CreateDirectory(Path.Combine(shared, "one")).FullName;
        string second = Directory.CreateDirectory(Path.Combine(shared, "two")).FullName;

        WorkspaceGrant one = await fixture.Store.GrantAsync(first, Ct);
        WorkspaceGrant two = await fixture.Store.GrantAsync(second, Ct);
        Assert.True(Has(shared));
        Assert.True(Has(fixture.Folder));

        await fixture.Store.RevokeAsync(one.WorkspaceId, Ct);
        Assert.True(Has(shared));

        await fixture.Store.RevokeAsync(two.WorkspaceId, Ct);
        Assert.False(Has(shared));
        Assert.False(Has(fixture.Folder));
    }

    [Fact]
    public async Task Adding_and_removing_the_entry_gives_back_the_folders_descriptor_byte_for_byte_and_touches_nothing_below()
    {
        await using ContainmentFixture fixture = await ContainmentFixture.CreateAsync();
        string folder = fixture.NewDirectory("above");

        // Marked auto-inherited, as every folder of a profile is: the mark must survive (measured 2026-12-03, a write that does
        // not ask for it drops it).
        var inheriting = new DirectorySecurity();
        inheriting.SetAccessRuleProtection(isProtected: false, preserveInheritance: false);
        new DirectoryInfo(folder).SetAccessControl(inheriting);
        string inside = Directory.CreateDirectory(Path.Combine(folder, "inside")).FullName;
        string[] before = [DirectoryAcl.ReadSddl(folder), DirectoryAcl.ReadSddl(inside)];
        Assert.Contains("D:AI(", before[0], StringComparison.Ordinal);

        ObjectAcl.Add(folder, TraverseFolders.Sid, TraverseFolders.Rights, AccessControlType.Allow);
        string during = DirectoryAcl.ReadSddl(inside);
        string folderDuring = DirectoryAcl.ReadSddl(folder);
        ObjectAcl.Remove(folder, TraverseFolders.Sid, AccessControlType.Allow);
        Assert.Equal(before[0][..before[0].IndexOf('(', StringComparison.Ordinal)], folderDuring[..folderDuring.IndexOf('(', StringComparison.Ordinal)], StringComparer.Ordinal);

        Assert.Equal(before[1], during, StringComparer.Ordinal);
        Assert.Equal(before, (string[])[DirectoryAcl.ReadSddl(folder), DirectoryAcl.ReadSddl(inside)], StringComparer.Ordinal);
    }

    [Fact]
    public async Task The_entry_allows_attributes_and_passing_through_and_nothing_inherits_it()
    {
        await using ContainmentFixture fixture = await ContainmentFixture.CreateAsync();
        string above = fixture.NewDirectory("above");
        await File.WriteAllTextAsync(Path.Combine(above, "secret.txt"), "not for containers", Ct);
        WorkspaceGrant grant = await fixture.Store.GrantAsync(Directory.CreateDirectory(Path.Combine(above, "ws")).FullName, Ct);

        FileSystemAccessRule entry = Assert.Single(Rules(above, explicitOnly: true));
        Assert.Equal(TraverseFolders.Rights, entry.FileSystemRights);
        Assert.Equal(InheritanceFlags.None, entry.InheritanceFlags);
        Assert.Empty(Rules(Path.Combine(above, "secret.txt"), explicitOnly: false));

        // The folder beside the workspace is neither listed nor read from inside.
        RunResult run = await fixture.RunAsync(ContainmentFixture.Request(grant, ContainmentTier.Write, fixture.NewSession(), Cmd, "/d", "/s", "/c", $"dir /b \"{above}\" & type \"{Path.Combine(above, "secret.txt")}\""));
        Assert.DoesNotContain("not for containers", run.Output, StringComparison.Ordinal);
        Assert.DoesNotContain("secret.txt", run.Output, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(ContainmentTier.ReadOnly)]
    [InlineData(ContainmentTier.Write)]
    public async Task A_container_reads_the_attributes_of_every_folder_above_its_workspace_up_to_the_profile_folder(ContainmentTier tier)
    {
        // The user's own folders above the temporary directory get the entry here, and lose it again with the revoke; one
        // that had it before keeps it.
        string sid = TraverseFolders.Sid;
        string[] userFolders = [.. TraverseFolders.Above(Path.GetTempPath(), floor: null), Path.TrimEndingDirectorySeparator(Path.GetTempPath())];
        string[] hadIt = [.. userFolders.Where(Has)];
        foreach (string folder in userFolders.Except(hadIt, StringComparer.OrdinalIgnoreCase))
        {
            TestManifest.Granting(folder, [sid], DirectoryAcl.ReadSddl(folder));
        }

        try
        {
            await using ContainmentFixture fixture = await ContainmentFixture.CreateAsync(userFolders: true);
            WorkspaceGrant grant = await fixture.GrantWorkspaceAsync();
            string sub = Directory.CreateDirectory(Path.Combine(grant.RootPath, "sub")).FullName;
            await File.WriteAllTextAsync(Path.Combine(sub, "file.js"), "x", Ct);

            RunResult stat = await fixture.RunAsync(ContainmentFixture.Request(grant, tier, fixture.NewSession(), ProbeToolchain.ProbePath, "stat", "--path", Path.Combine(sub, "file.js")));

            // From the user's profile folder down every folder answers; the volume root and the profiles folder, which only an
            // administrator may change, do not (measured 2026-12-03; the optional elevated step would add their entries).
            string profile = Path.TrimEndingDirectorySeparator(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile));
            string[] lines = [.. stat.Output.Split('\n', StringSplitOptions.TrimEntries).Where(static line => line.StartsWith("STAT ", StringComparison.Ordinal))];
            string[] above = [.. lines.Where(line => !GrantRules.IsOrIsInside(line[5..line.IndexOf(" attributes:", StringComparison.Ordinal)], profile))];
            Assert.Equal(2, above.Length);
            Assert.All(above, static line => Assert.Contains("attributes:5", line, StringComparison.Ordinal));
            Assert.All(lines.Except(above, StringComparer.Ordinal), static line => Assert.Contains("attributes:0 open:0", line, StringComparison.Ordinal));

        }
        finally
        {
            foreach (string folder in hadIt.Where(folder => !Has(folder)))
            {
                ObjectAcl.Add(folder, sid, TraverseFolders.Rights, AccessControlType.Allow);
            }

            foreach (string folder in userFolders.Except(hadIt, StringComparer.OrdinalIgnoreCase))
            {
                Assert.False(Has(folder), $"'{folder}' kept its traverse entry.");
                TestManifest.Revoked(folder, [sid]);
            }
        }
    }

    [Fact]
    public async Task Without_the_entries_above_it_a_container_cannot_read_the_attributes_of_the_folders_above_its_workspace()
    {
        // The control: an ordinary fixture puts entries only inside its own folder, so the user's folders above stay closed.
        await using ContainmentFixture fixture = await ContainmentFixture.CreateAsync();
        WorkspaceGrant grant = await fixture.GrantWorkspaceAsync();
        string temp = Path.TrimEndingDirectorySeparator(Path.GetTempPath());
        Assert.False(Has(temp), $"'{temp}' holds a traverse entry already, so the control cannot be made.");

        RunResult stat = await fixture.RunAsync(ContainmentFixture.Request(grant, ContainmentTier.Write, fixture.NewSession(), ProbeToolchain.ProbePath, "stat", "--path", grant.RootPath));

        Assert.Equal(1, stat.Exit.ExitCode);
        Assert.Contains($"STAT {temp} attributes:5", stat.Output, StringComparison.OrdinalIgnoreCase);
    }

    private static bool Has(string folder) => ObjectAcl.HasExplicit(folder, TraverseFolders.Sid, AccessControlType.Allow);

    private static FileSystemAccessRule[] Rules(string path, bool explicitOnly) =>
        [.. (Directory.Exists(path) ? (FileSystemSecurity)new DirectoryInfo(path).GetAccessControl() : new FileInfo(path).GetAccessControl())
            .GetAccessRules(true, !explicitOnly, typeof(System.Security.Principal.SecurityIdentifier))
            .Cast<FileSystemAccessRule>()
            .Where(static rule => string.Equals(rule.IdentityReference.Value, TraverseFolders.Sid, StringComparison.OrdinalIgnoreCase))];
}
