using System.Globalization;
using System.Security.AccessControl;
using Ag1.Domain.Containment;
using Ag1.Domain.Ports;
using Ag1.Security.Windows.Grants;
using Ag1.Security.Windows.Tests.Support;

namespace Ag1.Security.Windows.Tests.Grants;

/// <summary>
/// Audit 2026-12-02, C7: a grant is pending until it is verified; its propagation reports progress and can be cancelled, which
/// rolls it back; and a grant a crash left pending is rolled back when the Host starts, its entries purged, its check files
/// deleted by name and its scratch directories deleted.
/// </summary>
public sealed class GrantLifecycleTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task A_grant_reports_each_stage_and_its_propagation_and_ends_verified()
    {
        await using ContainmentFixture fixture = await ContainmentFixture.CreateAsync();
        string root = Tree(fixture, "workspace", folders: 20, filesEach: 60);
        var seen = new List<GrantProgress>();
        var progress = new Recorder(seen);

        GrantPlan plan = await fixture.Store.PrepareGrantAsync(root, Ct);
        WorkspaceGrant grant = await fixture.Store.ApplyGrantAsync(plan, consumption: null, progress, Ct);

        GrantProgress[] reports;
        lock (seen)
        {
            reports = [.. seen];
        }

        Assert.Equal(GrantProgress.Surveying, reports[0].Stage);
        Assert.Equal([GrantProgress.Verifying, GrantProgress.Finished], reports[^2..].Select(static report => report.Stage), StringComparer.Ordinal);
        GrantProgress[] propagating = [.. reports.Where(static report => string.Equals(report.Stage, GrantProgress.Propagating, StringComparison.Ordinal))];
        long total = 20 * 61;
        Assert.Equal([(0L, total), (total, total)], propagating.Select(static report => (report.Done, report.Total)));
        Assert.Empty(await fixture.Record.PendingWorkspaceGrantsAsync(Ct));
        Assert.Equal(grant, Assert.Single(await fixture.Store.ListAsync(Ct)));
    }

    [Fact]
    public async Task A_grant_cancelled_when_its_propagation_starts_is_rolled_back_completely()
    {
        await using ContainmentFixture fixture = await ContainmentFixture.CreateAsync();
        string root = Tree(fixture, "workspace", folders: 20, filesEach: 100);
        string deep = Path.Combine(root, "d19", "f99.txt");
        using var cancel = CancellationTokenSource.CreateLinkedTokenSource(Ct);
        var progress = new Recorder([], report =>
        {
            if (string.Equals(report.Stage, GrantProgress.Propagating, StringComparison.Ordinal))
            {
                cancel.Cancel();
            }
        });

        GrantPlan plan = await fixture.Store.PrepareGrantAsync(root, Ct);
        await Assert.ThrowsAnyAsync<OperationCanceledException>(async () => await fixture.Store.ApplyGrantAsync(plan, consumption: null, progress, cancel.Token));

        Assert.Empty(await fixture.Store.ListAsync(Ct));
        Assert.Empty(await fixture.Record.PendingWorkspaceGrantsAsync(Ct));
        string read = Ag1.Security.Windows.Profiles.CapabilitySids.Derive(CapabilityNames.WorkspaceRead(plan.WorkspaceId));
        string write = Ag1.Security.Windows.Profiles.CapabilitySids.Derive(CapabilityNames.WorkspaceWrite(plan.WorkspaceId));
        Assert.DoesNotContain(read, DirectoryAcl.ReadSddl(root), StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain(write, new FileInfo(deep).GetAccessControl().GetSecurityDescriptorSddlForm(System.Security.AccessControl.AccessControlSections.Access), StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task A_grant_a_crash_left_pending_is_rolled_back_when_the_host_starts()
    {
        await using ContainmentFixture fixture = await ContainmentFixture.CreateAsync();
        string root = fixture.NewDirectory("workspace");

        // The crash: the grant journaled pending, its entries on the root, its check files written, a session's scratch
        // made by a launch, and then nothing more: the steps the store takes, stopped before the verification is journaled.
        GrantPlan plan = await fixture.Store.PrepareGrantAsync(root, Ct);
        var grant = new WorkspaceGrant(
            plan.WorkspaceId,
            plan.RootPath,
            plan.VolumeSerial,
            plan.FileId,
            Ag1.Security.Windows.Profiles.CapabilitySids.Derive(CapabilityNames.WorkspaceRead(plan.WorkspaceId)),
            Ag1.Security.Windows.Profiles.CapabilitySids.Derive(CapabilityNames.WorkspaceWrite(plan.WorkspaceId)),
            CapabilityNames.Profile(plan.WorkspaceId),
            DirectoryAcl.ReadSddl(root));
        IReadOnlyList<string> owned = CapabilityNames.OwnedProfiles(plan.WorkspaceId, await fixture.StemOfAsync(grant));
        Ag1.Testing.Manifest.TestManifest.CreatingProfiles(owned);
        await fixture.Record.WorkspaceGrantedAsync(grant, [], hardLinkedFiles: 0, consumption: null, Ct);
        DirectoryAcl.GrantWorkspace(root, grant.ReadSid, grant.WriteSid);
        await fixture.RunAsync(ContainmentFixture.Request(grant, ContainmentTier.ReadOnly, fixture.NewSession(), ProbeToolchain.ProbePath, "identity"));
        string canary = Path.Combine(root, ".ag1s-grant-check-" + grant.WorkspaceId.Value.ToString("x32", CultureInfo.InvariantCulture));
        await File.WriteAllTextAsync(canary, "ag1s grant check", Ct);
        await File.WriteAllTextAsync(canary + ".w", "w", Ct);
        string sessions = Path.Combine(fixture.Options.DataRoot, "sessions");
        Assert.NotEmpty(Directory.GetDirectories(sessions));
        Assert.Equal(grant, Assert.Single(await fixture.Record.PendingWorkspaceGrantsAsync(Ct)));

        IReadOnlyList<Domain.Ids.WorkspaceId> rolledBack = await fixture.Acl.ReconcileAsync(Ct);

        Assert.Equal([grant.WorkspaceId], rolledBack);
        Assert.Empty(await fixture.Store.ListAsync(Ct));
        Assert.Empty(await fixture.Record.PendingWorkspaceGrantsAsync(Ct));
        Assert.False(File.Exists(canary));
        Assert.False(File.Exists(canary + ".w"));
        Assert.Empty(Directory.GetDirectories(sessions));
        Assert.DoesNotContain(grant.ReadSid, DirectoryAcl.ReadSddl(root), StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain(grant.WriteSid, DirectoryAcl.ReadSddl(root), StringComparison.OrdinalIgnoreCase);
        Assert.Equal(grant.PreGrantSddl, DirectoryAcl.ReadSddl(root), StringComparer.Ordinal);
        Assert.All(owned, static name => Assert.False(Ag1.Security.Windows.Profiles.AppContainerProfile.Exists(name), name));
        Ag1.Testing.Manifest.TestManifest.DeletedProfiles(owned);
    }

    [Fact]
    public async Task A_files_own_entries_survive_the_grant_and_its_revoke_and_the_descriptors_come_back_exactly()
    {
        await using ContainmentFixture fixture = await ContainmentFixture.CreateAsync();
        string root = Tree(fixture, "workspace", folders: 2, filesEach: 3);
        string file = Path.Combine(root, "d1", "f2.txt");
        var users = new System.Security.Principal.SecurityIdentifier("S-1-5-32-545");
        FileSecurity security = new FileInfo(file).GetAccessControl();
        security.AddAccessRule(new FileSystemAccessRule(users, FileSystemRights.ReadAttributes, AccessControlType.Deny));
        new FileInfo(file).SetAccessControl(security);
        string[] before = [DirectoryAcl.ReadSddl(root), DirectoryAcl.ReadSddl(Path.Combine(root, "d1")), Sddl(file)];

        WorkspaceGrant grant = await fixture.Store.GrantAsync(root, Ct);
        string during = Sddl(file);
        await fixture.Store.RevokeAsync(grant.WorkspaceId, Ct);

        Assert.Matches(@"\(D;;[^;]+;;;BU\)", during);
        Assert.Contains(grant.WriteSid, during, StringComparison.OrdinalIgnoreCase);
        Assert.Equal(before, (string[])[DirectoryAcl.ReadSddl(root), DirectoryAcl.ReadSddl(Path.Combine(root, "d1")), Sddl(file)], StringComparer.Ordinal);
    }

    private static string Sddl(string file) => new FileInfo(file).GetAccessControl().GetSecurityDescriptorSddlForm(AccessControlSections.Owner | AccessControlSections.Group | AccessControlSections.Access);

    [Fact]
    public async Task A_verified_grant_is_left_alone_when_the_host_starts()
    {
        await using ContainmentFixture fixture = await ContainmentFixture.CreateAsync();
        WorkspaceGrant grant = await fixture.GrantWorkspaceAsync();

        Assert.Empty(await fixture.Acl.ReconcileAsync(Ct));

        Assert.Equal(grant, Assert.Single(await fixture.Store.ListAsync(Ct)));
        Assert.Contains(grant.WriteSid, DirectoryAcl.ReadSddl(grant.RootPath), StringComparison.OrdinalIgnoreCase);
    }

    private static string Tree(ContainmentFixture fixture, string name, int folders, int filesEach)
    {
        string root = fixture.NewDirectory(name);
        for (int folder = 0; folder < folders; folder++)
        {
            string directory = Directory.CreateDirectory(Path.Combine(root, "d" + folder.ToString(CultureInfo.InvariantCulture))).FullName;
            for (int file = 0; file < filesEach; file++)
            {
                File.WriteAllText(Path.Combine(directory, "f" + file.ToString(CultureInfo.InvariantCulture) + ".txt"), "x");
            }
        }

        return root;
    }

    /// <summary>Keeps every report, and acts on it at once on the reporting thread.</summary>
    private sealed class Recorder(List<GrantProgress> seen, Action<GrantProgress>? act = null) : IProgress<GrantProgress>
    {
        public void Report(GrantProgress value)
        {
            lock (seen)
            {
                seen.Add(value);
            }

            act?.Invoke(value);
        }
    }
}
