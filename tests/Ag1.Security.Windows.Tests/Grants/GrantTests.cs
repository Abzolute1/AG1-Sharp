using System.Security.AccessControl;
using System.Security.Principal;
using Ag1.Contracts.Events;
using Ag1.Domain.Containment;
using Ag1.Domain.Errors;
using Ag1.Domain.Ids;
using Ag1.Domain.Ports;
using Ag1.Domain.Primitives;
using Ag1.Journal;
using Ag1.Journal.Rows;
using Ag1.Security.Windows.Grants;
using Ag1.Security.Windows.Launching;
using Ag1.Security.Windows.Profiles;
using Ag1.Security.Windows.Tests.Support;

namespace Ag1.Security.Windows.Tests.Grants;

/// <summary>
/// Design spec AC-2.07: after a grant the tiers behave as the matrix says; after a revoke the root's security
/// descriptor is byte for byte what it was, the profile is gone, and nothing of the grant is left on disk.
/// </summary>
public sealed class GrantTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task After_a_grant_the_read_only_tier_reads_what_was_already_there_and_only_the_write_tier_writes()
    {
        await using ContainmentFixture fixture = await ContainmentFixture.CreateAsync();
        string root = fixture.NewDirectory("workspace");
        string old = Path.Combine(Directory.CreateDirectory(Path.Combine(root, "sub", "deep")).FullName, "old.txt");
        await File.WriteAllTextAsync(old, "there before the grant", Ct);

        WorkspaceGrant grant = await fixture.Store.GrantAsync(root, Ct);
        RunResult readOnly = await fixture.RunAsync(ContainmentFixture.Request(grant, ContainmentTier.ReadOnly, fixture.NewSession(), ProbeToolchain.ProbePath, "check-grant", "--file", old));
        RunResult write = await fixture.RunAsync(ContainmentFixture.Request(grant, ContainmentTier.Write, fixture.NewSession(), ProbeToolchain.ProbePath, "check-grant", "--file", old));

        Assert.Equal(AclWorkspaceGrantStore.ReadOnlyResult, readOnly.Exit.ExitCode);
        Assert.Equal(AclWorkspaceGrantStore.ReadWriteResult, write.Exit.ExitCode);
        Assert.Equal(root, grant.RootPath, StringComparer.OrdinalIgnoreCase);
        Assert.Equal(CapabilityNames.Profile(grant.WorkspaceId), grant.ProfileName);
        Assert.Equal(CapabilitySids.Derive(CapabilityNames.WorkspaceRead(grant.WorkspaceId)), grant.ReadSid);
        Assert.Equal(CapabilitySids.Derive(CapabilityNames.WorkspaceWrite(grant.WorkspaceId)), grant.WriteSid);
        Assert.All(CapabilityNames.ContainerProfiles(await fixture.StemOfAsync(grant)), static name => Assert.True(AppContainerProfile.Exists(name), name));
        Assert.Equal(grant, await fixture.Store.FindAsync(grant.WorkspaceId, Ct));
        Assert.Equal([grant], await fixture.Store.ListAsync(Ct));
        Assert.Equal(["old.txt"], TestWorkspace.NamesIn(Path.GetDirectoryName(old)!));
        Assert.Equal(["sub"], TestWorkspace.NamesIn(root));
    }

    [Fact]
    public async Task The_read_only_tier_reads_a_program_in_the_workspace_and_cannot_run_it_while_the_write_tier_can()
    {
        // Audit 2026-12-02, C10: the read capability lists and traverses directories and reads files, and executes nothing.
        await using ContainmentFixture fixture = await ContainmentFixture.CreateAsync();
        WorkspaceGrant grant = await fixture.GrantWorkspaceAsync();
        string program = Path.Combine(Directory.CreateDirectory(Path.Combine(grant.RootPath, "bin")).FullName, "tool.exe");
        File.Copy(ProbeToolchain.ProbePath, program);

        RunResult readOnlyRun = await fixture.RunAsync(Exec(grant, ContainmentTier.ReadOnly, fixture.NewSession(), program));
        RunResult readOnlyRead = await fixture.RunAsync(ContainmentFixture.Request(grant, ContainmentTier.ReadOnly, fixture.NewSession(), "cmd.exe", "/d", "/c", $"copy /b {program} NUL"));
        RunResult writeRun = await fixture.RunAsync(Exec(grant, ContainmentTier.Write, fixture.NewSession(), program));

        Assert.Equal("REFUSED 5", readOnlyRun.Output.Trim());
        Assert.True(readOnlyRead.Exit.ExitCode == 0, readOnlyRead.Output + readOnlyRead.Error);
        Assert.Equal("STARTED exit:7", writeRun.Output.Trim());

        // The entries themselves: on directories the read capability traverses, on files it only reads.
        FileSystemRights onFile = RightsOf(new FileInfo(program).GetAccessControl().GetAccessRules(true, true, typeof(SecurityIdentifier)), grant.ReadSid);
        FileSystemRights onDirectory = RightsOf(new DirectoryInfo(Path.GetDirectoryName(program)!).GetAccessControl().GetAccessRules(true, true, typeof(SecurityIdentifier)), grant.ReadSid);
        Assert.Equal(DirectoryAcl.Read, onFile);
        Assert.Equal(DirectoryAcl.ReadAndExecute, onDirectory);
    }

    [Fact]
    public async Task The_descriptor_is_journaled_before_the_directory_is_touched()
    {
        await using ContainmentFixture fixture = await ContainmentFixture.CreateAsync();
        string root = fixture.NewDirectory("workspace");
        string before = DirectoryAcl.ReadSddl(root);

        WorkspaceGrant grant = await fixture.Store.GrantAsync(root, Ct);

        await using JournalReader reader = fixture.Journal.OpenReader();
        IReadOnlyList<JournalEvent> events = await reader.ReadStreamAsync(StreamId.ForWorkspace(grant.WorkspaceId), new StreamVersion(0), JournalReader.MaxPageSize, Ct);
        var granted = (WorkspaceGranted)EventRegistry.Decode(events[0].Type, events[0].SchemaVersion, events[0].Payload.Span);
        Assert.Equal(EventTypes.WorkspaceGranted, events[0].Type);
        Assert.Equal(before, granted.PreGrantSddl, StringComparer.Ordinal);
        Assert.Equal(before, grant.PreGrantSddl, StringComparer.Ordinal);
        Assert.NotEqual(before, DirectoryAcl.ReadSddl(root), StringComparer.Ordinal);
        Assert.True(DirectoryAcl.HasEntry(root, grant.ReadSid));
        Assert.True(DirectoryAcl.HasEntry(root, grant.WriteSid));
    }

    [Fact]
    public async Task After_a_revoke_every_descriptor_is_byte_for_byte_what_it_was_and_nothing_is_left()
    {
        await using ContainmentFixture fixture = await ContainmentFixture.CreateAsync();
        string root = fixture.NewDirectory("workspace");
        string child = Directory.CreateDirectory(Path.Combine(root, "child")).FullName;
        string file = Path.Combine(child, "file.txt");
        await File.WriteAllTextAsync(file, "x", Ct);
        string rootBefore = DirectoryAcl.ReadSddl(root);
        string childBefore = DirectoryAcl.ReadSddl(child);
        string fileBefore = FileSddl(file);
        WorkspaceGrant grant = await fixture.Store.GrantAsync(root, Ct);
        SessionId session = fixture.NewSession();
        await fixture.RunAsync(ContainmentFixture.Request(grant, ContainmentTier.Write, session, "cmd.exe", "/c", "ver"));
        string sessionDirectory = Path.Combine(fixture.Options.DataRoot, "sessions", session.ToString());
        Assert.True(Directory.Exists(sessionDirectory));
        Assert.NotEqual(fileBefore, FileSddl(file), StringComparer.Ordinal);

        await fixture.Store.RevokeAsync(grant.WorkspaceId, Ct);

        Assert.Equal(rootBefore, DirectoryAcl.ReadSddl(root), StringComparer.Ordinal);
        Assert.Equal(grant.PreGrantSddl, DirectoryAcl.ReadSddl(root), StringComparer.Ordinal);
        Assert.Equal(childBefore, DirectoryAcl.ReadSddl(child), StringComparer.Ordinal);
        Assert.Equal(fileBefore, FileSddl(file), StringComparer.Ordinal);
        IReadOnlyList<string> owned = await fixture.OwnedProfilesAsync(grant.WorkspaceId);
        Assert.All(owned, static name => Assert.False(AppContainerProfile.Exists(name), name));
        Assert.All(owned, static name => Assert.False(Directory.Exists(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Packages", name)), name));
        Assert.False(Directory.Exists(sessionDirectory));
        Assert.Null(await fixture.Store.FindAsync(grant.WorkspaceId, Ct));
        Assert.Empty(await fixture.Store.ListAsync(Ct));
        await using JournalReader reader = fixture.Journal.OpenReader();
        Assert.Equal(GrantState.Revoked, (await reader.FindWorkspaceGrantAsync(grant.WorkspaceId, Ct))!.State);
        ContainmentException again = await Assert.ThrowsAsync<ContainmentException>(async () => await fixture.Store.RevokeAsync(grant.WorkspaceId, Ct));
        Assert.Equal(ErrorCodes.GrantNotFound, again.Code);
    }

    [Fact]
    public async Task Revoking_one_workspace_leaves_another_and_its_sessions_alone()
    {
        await using ContainmentFixture fixture = await ContainmentFixture.CreateAsync();
        WorkspaceGrant first = await fixture.GrantWorkspaceAsync("first");
        WorkspaceGrant second = await fixture.GrantWorkspaceAsync("second");
        SessionId kept = fixture.NewSession();
        await fixture.RunAsync(ContainmentFixture.Request(second, ContainmentTier.Write, kept, "cmd.exe", "/c", "ver"));

        await fixture.Store.RevokeAsync(first.WorkspaceId, Ct);
        RunResult stillWorks = await fixture.RunAsync(ContainmentFixture.Request(second, ContainmentTier.ReadOnly, kept, "cmd.exe", "/c", "ver"));

        Assert.Equal(0, stillWorks.Exit.ExitCode);
        Assert.True(Directory.Exists(Path.Combine(fixture.Options.DataRoot, "sessions", kept.ToString(), SessionScratch.DirectoryName(ContainmentTier.Write, ContainerRole.Tier))));
        Assert.Equal([second], await fixture.Store.ListAsync(Ct));
        Assert.NotEqual(first.ReadSid, second.ReadSid, StringComparer.Ordinal);
    }

    [Fact]
    public async Task A_grant_that_does_not_verify_is_undone_completely()
    {
        await using ContainmentFixture fixture = await ContainmentFixture.CreateAsync();
        string root = fixture.NewDirectory("workspace");
        string before = DirectoryAcl.ReadSddl(root);

        // This launcher runs every probe in the write tier, so the read-only check reports that it could write.
        var store = new AclWorkspaceGrantStore(fixture.Options, fixture.Record, new AlwaysWriteTierLauncher(fixture.Launcher), fixture.Journal.Ids);
        ContainmentException error = await Assert.ThrowsAsync<ContainmentException>(async () => await store.GrantAsync(root, Ct));

        Assert.Equal(ErrorCodes.GrantVerificationFailed, error.Code);
        Assert.Equal(ErrorClass.Containment, error.Class);
        await RequireUndoneAsync(fixture, root, before);
    }

    [Fact]
    public async Task A_grant_whose_probe_cannot_be_started_is_undone_completely()
    {
        await using ContainmentFixture fixture = await ContainmentFixture.CreateAsync();
        string root = fixture.NewDirectory("workspace");
        string before = DirectoryAcl.ReadSddl(root);
        ContainmentOptions noProbe = fixture.Options with { ProbeExecutable = Path.Combine(fixture.NewDirectory("empty"), "ag1s-probe.exe") };

        var store = new AclWorkspaceGrantStore(noProbe, fixture.Record, new AppContainerLauncher(noProbe, fixture.Record, fixture.Journal.Clock), fixture.Journal.Ids);
        ContainmentException error = await Assert.ThrowsAsync<ContainmentException>(async () => await store.GrantAsync(root, Ct));

        Assert.Equal(ErrorCodes.ExecutableNotFound, error.Code);
        await RequireUndoneAsync(fixture, root, before);
    }

    /// <summary>The probe starting <paramref name="program"/>, a copy of itself, as any program in the tier would.</summary>
    private static LaunchRequest Exec(WorkspaceGrant grant, ContainmentTier tier, SessionId session, string program) =>
        ContainmentFixture.Request(grant, tier, session, ProbeToolchain.ProbePath, "exec", "--file", program, "--arguments", "hang --exit 7");

    /// <summary>What the allow rules for <paramref name="sid"/> that apply to the object itself give together.</summary>
    private static FileSystemRights RightsOf(AuthorizationRuleCollection rules, string sid) =>
        rules.Cast<FileSystemAccessRule>()
            .Where(rule => rule.AccessControlType == AccessControlType.Allow && string.Equals(rule.IdentityReference.Value, sid, StringComparison.OrdinalIgnoreCase) && !rule.PropagationFlags.HasFlag(PropagationFlags.InheritOnly))
            .Aggregate(default(FileSystemRights), static (all, rule) => all | rule.FileSystemRights);

    private static string FileSddl(string file) =>
        new FileInfo(file).GetAccessControl().GetSecurityDescriptorSddlForm(System.Security.AccessControl.AccessControlSections.Owner | System.Security.AccessControl.AccessControlSections.Group | System.Security.AccessControl.AccessControlSections.Access);

    private static async Task RequireUndoneAsync(ContainmentFixture fixture, string root, string sddlBefore)
    {
        Assert.Equal(sddlBefore, DirectoryAcl.ReadSddl(root), StringComparer.Ordinal);
        Assert.Empty(TestWorkspace.NamesIn(root));
        Assert.Empty(await fixture.Store.ListAsync(Ct));
        await using JournalReader reader = fixture.Journal.OpenReader();
        JournalStatistics statistics = await reader.GetStatisticsAsync(Ct);
        Assert.Equal(1, statistics.WorkspaceGrants);
        IReadOnlyList<JournalEvent> all = await reader.ReadAsync(new Seq(1), JournalReader.MaxPageSize, Ct);
        JournalEvent granted = all.Single(static e => string.Equals(e.Type, EventTypes.WorkspaceGranted, StringComparison.Ordinal));
        Assert.True(granted.Stream.TryGetWorkspaceId(out WorkspaceId workspace));
        Assert.Equal(EventTypes.WorkspaceRevoked, all[^1].Type);
        Assert.All(await fixture.OwnedProfilesAsync(workspace), static name => Assert.False(AppContainerProfile.Exists(name), name));
    }

    /// <summary>Runs whatever is asked in the write tier, as a faulty grant would if its read-only tier could write.</summary>
    private sealed class AlwaysWriteTierLauncher : IContainmentLauncher
    {
        private readonly IContainmentLauncher _real;

        public AlwaysWriteTierLauncher(IContainmentLauncher real) => _real = real;

        public ValueTask<IContainedProcess> LaunchAsync(LaunchRequest request, CancellationToken cancellationToken) =>
            _real.LaunchAsync(request with { Tier = ContainmentTier.Write }, cancellationToken);
    }
}
