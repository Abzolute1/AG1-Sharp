using System.Diagnostics;
using System.Globalization;
using Ag1.Domain.Containment;
using Ag1.Domain.Ids;
using Ag1.Domain.Ports;
using Ag1.Security.Windows.Profiles;
using Ag1.Security.Windows.Tests.Support;

namespace Ag1.Security.Windows.Tests.Launcher;

/// <summary>
/// Audit 2026-12-02, C1: a process of one tier must not be able to run code in a live process of another. Each tier of a
/// workspace, and the write tier's verifiers, run in an AppContainer of their own; Windows gives a container's processes
/// to that container alone, so <c>OpenProcess</c> with any right that writes memory, starts a thread or duplicates a
/// handle is refused across containers. Measured before the change, with one container for every tier: a T1 process
/// opened a live T2 process with all of them.
/// </summary>
public sealed class TierIdentityTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Theory]
    [InlineData(ContainmentTier.ReadOnly, ContainerRole.Tier, ContainmentTier.Write, ContainerRole.Tier)]
    [InlineData(ContainmentTier.ReadOnly, ContainerRole.Tier, ContainmentTier.WriteNet, ContainerRole.Tier)]
    [InlineData(ContainmentTier.ReadOnly, ContainerRole.Tier, ContainmentTier.Write, ContainerRole.Verifier)]
    [InlineData(ContainmentTier.Write, ContainerRole.Tier, ContainmentTier.Write, ContainerRole.Verifier)]
    [InlineData(ContainmentTier.Write, ContainerRole.Verifier, ContainmentTier.Write, ContainerRole.Tier)]
    [InlineData(ContainmentTier.Write, ContainerRole.Tier, ContainmentTier.WriteNet, ContainerRole.Tier)]
    [InlineData(ContainmentTier.WriteNet, ContainerRole.Tier, ContainmentTier.Write, ContainerRole.Tier)]
    [InlineData(ContainmentTier.Write, ContainerRole.Tier, ContainmentTier.ReadOnly, ContainerRole.Tier)]
    public async Task A_process_of_one_container_cannot_open_a_live_process_of_another_to_run_code_in_it(
        ContainmentTier openerTier, ContainerRole openerRole, ContainmentTier targetTier, ContainerRole targetRole)
    {
        await using ContainmentFixture fixture = await ContainmentFixture.CreateAsync();
        WorkspaceGrant grant = await fixture.GrantWorkspaceAsync();
        SessionId session = fixture.NewSession();

        IContainedProcess target = await fixture.Launcher.LaunchAsync(Hang(grant, targetTier, targetRole, session), Ct);
        await using (target)
        {
            int pid = await ReadPidAsync(target);
            RunResult opened = await fixture.RunAsync(OpenProcess(grant, openerTier, openerRole, session, pid));

            Assert.True(opened.Exit.ExitCode == 0, $"exit {opened.Exit.ExitCode}:\n{opened.Output}{opened.Error}");
            Assert.Equal(5, opened.Lines.Count(static line => line.StartsWith("BLOCKED ", StringComparison.Ordinal)));
            Assert.All(opened.Lines, static line => Assert.EndsWith(" 5", line, StringComparison.Ordinal));
            Assert.NotEqual(opened.Receipt.TokenFacts.ContainerSid, target.Receipt.TokenFacts.ContainerSid, StringComparer.OrdinalIgnoreCase);
        }
    }

    [Fact]
    public async Task The_probe_finds_a_process_of_its_own_container_open_and_one_outside_every_container_finds_it_open_too()
    {
        // The positive controls of the test above: the same attempt in the same container, and from outside every container.
        await using ContainmentFixture fixture = await ContainmentFixture.CreateAsync();
        WorkspaceGrant grant = await fixture.GrantWorkspaceAsync();
        SessionId session = fixture.NewSession();

        IContainedProcess target = await fixture.Launcher.LaunchAsync(Hang(grant, ContainmentTier.Write, ContainerRole.Tier, session), Ct);
        await using (target)
        {
            int pid = await ReadPidAsync(target);
            RunResult same = await fixture.RunAsync(OpenProcess(grant, ContainmentTier.Write, ContainerRole.Tier, session, pid));
            (int outsideExit, string outside) = RunOutside(pid);

            Assert.True(same.Exit.ExitCode == 1, $"exit {same.Exit.ExitCode}:\n{same.Output}{same.Error}");
            Assert.Equal(5, same.Lines.Count(static line => line.StartsWith("ALLOWED ", StringComparison.Ordinal)));
            Assert.True(outsideExit == 1, outside);
        }
    }

    [Theory]
    [InlineData(ContainmentTier.ReadOnly, ContainerRole.Tier, "t1")]
    [InlineData(ContainmentTier.Write, ContainerRole.Tier, "t2")]
    [InlineData(ContainmentTier.WriteNet, ContainerRole.Tier, "t3")]
    [InlineData(ContainmentTier.Write, ContainerRole.Verifier, "vf")]
    public async Task Each_container_runs_under_the_profile_of_its_own_name(ContainmentTier tier, ContainerRole role, string suffix)
    {
        await using ContainmentFixture fixture = await ContainmentFixture.CreateAsync();
        WorkspaceGrant grant = await fixture.GrantWorkspaceAsync();
        string profile = await fixture.StemOfAsync(grant) + "." + suffix;
        SessionId session = fixture.NewSession();

        RunResult run = await fixture.RunAsync(ContainmentFixture.Request(grant, tier, session, "cmd.exe", "/c", "ver") with { Role = role });

        Assert.Equal(profile, await fixture.ProfileOfAsync(grant, tier, role), StringComparer.Ordinal);
        Assert.Equal(AppContainerProfile.SidOf(profile), run.Receipt.TokenFacts.ContainerSid, StringComparer.Ordinal);
        Assert.Equal(CapabilitySids.ForTier(tier, grant.WorkspaceId, session, role), run.Receipt.TokenFacts.CapabilitySids, StringComparer.Ordinal);
        Assert.True(AppContainerProfile.Exists(profile));
    }

    [Fact]
    public async Task A_grant_creates_a_profile_for_each_container_and_a_revoke_deletes_them_all()
    {
        await using ContainmentFixture fixture = await ContainmentFixture.CreateAsync();
        WorkspaceGrant grant = await fixture.GrantWorkspaceAsync();
        IReadOnlyList<string> containers = CapabilityNames.ContainerProfiles(await fixture.StemOfAsync(grant));

        Assert.All(containers, static name => Assert.True(AppContainerProfile.Exists(name), name));
        Assert.Equal(4, containers.Select(AppContainerProfile.SidOf).Distinct(StringComparer.OrdinalIgnoreCase).Count());
        Assert.False(AppContainerProfile.Exists(grant.ProfileName));

        await fixture.Store.RevokeAsync(grant.WorkspaceId, Ct);

        Assert.All(await fixture.OwnedProfilesAsync(grant.WorkspaceId), static name => Assert.False(AppContainerProfile.Exists(name), name));
    }

    [Fact]
    public async Task A_grant_made_before_its_containers_had_their_own_names_is_upgraded_at_its_next_launch()
    {
        // What grants of before left: the single profile (before audit 2026-12-02, C1) and the profiles named by the workspace's id
        // (until 2026-12-03), and none of the containers' own. They are only registered here, never run in, so they take no entry
        // of Windows' table of containers.
        await using ContainmentFixture fixture = await ContainmentFixture.CreateAsync();
        WorkspaceGrant grant = await fixture.GrantWorkspaceAsync();
        foreach (string name in CapabilityNames.ContainerProfiles(await fixture.StemOfAsync(grant)))
        {
            AppContainerProfile.Delete(name);
        }

        string[] before = [grant.ProfileName, .. CapabilityNames.LegacyContainerProfiles(grant.WorkspaceId)];
        foreach (string name in before)
        {
            AppContainerProfile.Ensure(name);
        }

        RunResult run = await fixture.RunAsync(ContainmentFixture.Request(grant, ContainmentTier.Write, fixture.NewSession(), "cmd.exe", "/c", "ver"));

        string write = await fixture.ProfileOfAsync(grant, ContainmentTier.Write);
        Assert.True(run.Exit.ExitCode == 0, run.Error);
        Assert.True(AppContainerProfile.Exists(write));
        Assert.Equal(AppContainerProfile.SidOf(write), run.Receipt.TokenFacts.ContainerSid, StringComparer.Ordinal);
        Assert.All(before, static name => Assert.False(AppContainerProfile.Exists(name), name));
    }

    private static LaunchRequest Hang(WorkspaceGrant grant, ContainmentTier tier, ContainerRole role, SessionId session) =>
        ContainmentFixture.Request(grant, tier, session, ProbeToolchain.ProbePath, "hang") with { Role = role };

    private static LaunchRequest OpenProcess(WorkspaceGrant grant, ContainmentTier tier, ContainerRole role, SessionId session, int pid) =>
        ContainmentFixture.Request(grant, tier, session, ProbeToolchain.ProbePath, "open-process", "--pid", pid.ToString(CultureInfo.InvariantCulture)) with { Role = role };

    /// <summary>The probe run outside every container, as the user: its exit code and its output.</summary>
    private static (int ExitCode, string Output) RunOutside(int pid)
    {
        var start = new ProcessStartInfo(ProbeToolchain.ProbePath, ["open-process", "--pid", pid.ToString(CultureInfo.InvariantCulture)])
        {
            CreateNoWindow = true,
            UseShellExecute = false,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
        };
        using Process process = Process.Start(start)!;
        string output = process.StandardOutput.ReadToEnd() + process.StandardError.ReadToEnd();
        process.WaitForExit();
        return (process.ExitCode, output);
    }

    private static async Task<int> ReadPidAsync(IContainedProcess process)
    {
        using var output = new StreamReader(process.StandardOutput, System.Text.Encoding.UTF8, detectEncodingFromByteOrderMarks: false, bufferSize: 256, leaveOpen: true);
        string line = (await output.ReadLineAsync(Ct))!;
        Assert.StartsWith("PID ", line, StringComparison.Ordinal);
        return int.Parse(line[4..], CultureInfo.InvariantCulture);
    }
}
