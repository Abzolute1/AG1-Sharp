using System.Globalization;
using Ag1.Contracts.Events;
using Ag1.Domain.Containment;
using Ag1.Domain.Errors;
using Ag1.Domain.Ports;
using Ag1.Domain.Primitives;
using Ag1.Journal;
using Ag1.Security.Windows.Launching;
using Ag1.Security.Windows.Profiles;
using Ag1.Security.Windows.Tests.Support;

namespace Ag1.Security.Windows.Tests.Launcher;

/// <summary>
/// Design spec AC-2.03, first half: for every launch the receipt's job limits and user-interface restrictions
/// equal what was requested, and the token facts are exactly the tier's.
/// </summary>
public sealed class ReadbackTests
{
    private const long Gibibyte = 1L << 30;

    public static TheoryData<ContainmentTier, long, int> Tiers => new()
    {
        { ContainmentTier.ReadOnly, 2 * Gibibyte, 64 },
        { ContainmentTier.Write, 4 * Gibibyte, 256 },
        { ContainmentTier.WriteNet, 4 * Gibibyte, 256 },
    };

    [Theory]
    [MemberData(nameof(Tiers))]
    public async Task The_receipt_carries_the_tiers_limits_exactly_as_the_system_reports_them(ContainmentTier tier, long memory, int processes)
    {
        await using ContainmentFixture fixture = await ContainmentFixture.CreateAsync();
        WorkspaceGrant grant = await fixture.GrantWorkspaceAsync();

        RunResult run = await fixture.RunAsync(ContainmentFixture.Request(grant, tier, fixture.NewSession(), "cmd.exe", "/c", "ver"));

        Assert.True(run.Exit.ExitCode == 0, run.Error);
        Assert.Equal(new JobLimits(0x2608, memory, processes, 0xFF, 0x5, 9_500), run.Receipt.JobLimitsReadBack);
        Assert.True(run.Receipt.Pid > 0);
        Assert.True(run.Receipt.TokenFacts.InJob);
        Assert.False(run.Receipt.TokenFacts.IsElevated);
    }

    [Theory]
    [InlineData(ContainmentTier.ReadOnly)]
    [InlineData(ContainmentTier.Write)]
    [InlineData(ContainmentTier.WriteNet)]
    public async Task An_app_container_tier_has_its_container_and_exactly_its_capabilities(ContainmentTier tier)
    {
        await using ContainmentFixture fixture = await ContainmentFixture.CreateAsync();
        WorkspaceGrant grant = await fixture.GrantWorkspaceAsync();
        LaunchRequest request = ContainmentFixture.Request(grant, tier, fixture.NewSession(), "cmd.exe", "/c", "ver");

        TokenFacts facts = (await fixture.RunAsync(request)).Receipt.TokenFacts;

        Assert.True(facts.IsAppContainer);
        Assert.Equal(AppContainerProfile.SidOf(await fixture.ProfileOfAsync(grant, tier)), facts.ContainerSid, StringComparer.Ordinal);
        Assert.Equal(CapabilitySids.ForTier(tier, grant.WorkspaceId, request.SessionId), facts.CapabilitySids, StringComparer.Ordinal);
        Assert.Equal(tier != ContainmentTier.ReadOnly, facts.CapabilitySids.Contains(grant.WriteSid, StringComparer.Ordinal));

        // Plan revision 7: no tier's token holds the internet capability, the network tier's included. Revision 32:
        // nor either capability that would let it accept a connection from the network (S-P2-05).
        Assert.DoesNotContain(CapabilitySids.InternetClient, facts.CapabilitySids, StringComparer.Ordinal);
        Assert.Empty(facts.CapabilitySids.Intersect(CapabilitySids.Network, StringComparer.OrdinalIgnoreCase));
    }

    [Fact]
    public async Task Tighter_limits_than_the_tiers_are_applied_and_read_back()
    {
        await using ContainmentFixture fixture = await ContainmentFixture.CreateAsync();
        WorkspaceGrant grant = await fixture.GrantWorkspaceAsync();
        LaunchRequest request = ContainmentFixture.Request(grant, ContainmentTier.ReadOnly, fixture.NewSession(), "cmd.exe", "/c", "ver") with
        {
            ResourceCaps = new ResourceCaps(Gibibyte, 32),
        };

        RunResult run = await fixture.RunAsync(request);

        Assert.Equal(JobLimits.For(new ResourceCaps(Gibibyte, 32)), run.Receipt.JobLimitsReadBack);
    }

    [Fact]
    public async Task A_configured_tier_ceiling_is_the_default_and_the_most_a_launch_may_ask_for()
    {
        // Audit 2026-12-02, C6: the ceiling of a tier is a setting of the containment options; a tier not named keeps the plan's.
        await using ContainmentFixture fixture = await ContainmentFixture.CreateAsync();
        WorkspaceGrant grant = await fixture.GrantWorkspaceAsync();
        ContainmentOptions options = fixture.Options with
        {
            TierCeilings = new Dictionary<ContainmentTier, ResourceCaps> { [ContainmentTier.Write] = new ResourceCaps(6 * Gibibyte, 300), [ContainmentTier.WriteNet] = new ResourceCaps(0, 1) },
        };
        var launcher = new AppContainerLauncher(options, fixture.Record, fixture.Journal.Clock);
        LaunchRequest write = ContainmentFixture.Request(grant, ContainmentTier.Write, fixture.NewSession(), "cmd.exe", "/c", "ver");

        IContainedProcess raised = await launcher.LaunchAsync(write, TestContext.Current.CancellationToken);
        await using (raised)
        {
            raised.StandardInput.Close();
            await raised.Completion;
        }

        IContainedProcess readOnly = await launcher.LaunchAsync(write with { Tier = ContainmentTier.ReadOnly }, TestContext.Current.CancellationToken);
        await using (readOnly)
        {
            readOnly.StandardInput.Close();
            await readOnly.Completion;
        }

        ContainmentException beyond = await Assert.ThrowsAsync<ContainmentException>(
            async () => await launcher.LaunchAsync(write with { ResourceCaps = new ResourceCaps(6 * Gibibyte, 301) }, TestContext.Current.CancellationToken));
        ContainmentException unusable = await Assert.ThrowsAsync<ContainmentException>(
            async () => await launcher.LaunchAsync(write with { Tier = ContainmentTier.WriteNet }, TestContext.Current.CancellationToken));

        Assert.Equal(JobLimits.For(new ResourceCaps(6 * Gibibyte, 300)), raised.Receipt.JobLimitsReadBack);
        Assert.Equal(JobLimits.For(ResourceCaps.DefaultFor(ContainmentTier.ReadOnly)), readOnly.Receipt.JobLimitsReadBack);
        Assert.Equal(ErrorCodes.LaunchRequestInvalid, beyond.Code);
        Assert.Equal(ErrorCodes.LaunchRequestInvalid, unusable.Code);
    }

    [Fact]
    public async Task A_launch_and_its_exit_are_journaled_on_the_workspace_stream_with_the_proof()
    {
        await using ContainmentFixture fixture = await ContainmentFixture.CreateAsync();
        WorkspaceGrant grant = await fixture.GrantWorkspaceAsync();
        LaunchRequest request = ContainmentFixture.Request(grant, ContainmentTier.Write, fixture.NewSession(), "cmd.exe", "/c", "exit 7");

        RunResult run = await fixture.RunAsync(request);

        await using JournalReader reader = fixture.Journal.OpenReader();
        IReadOnlyList<JournalEvent> events = await reader.ReadStreamAsync(StreamId.ForWorkspace(grant.WorkspaceId), new StreamVersion(0), JournalReader.MaxPageSize, TestContext.Current.CancellationToken);
        JournalEvent launched = events[^2];
        JournalEvent exited = events[^1];
        Assert.Equal(
            new ContainmentLaunched(
                request.SessionId, run.Receipt.Pid, ContainmentTier.Write, run.Receipt.TokenFacts.CapabilitySids, run.Receipt.JobLimitsReadBack, run.Receipt.ExecutablePath, run.Receipt.ExecutableSha256,
                ExecutableVolumeSerial: run.Receipt.ExecutableVolumeSerial!.Value.ToString("x16", CultureInfo.InvariantCulture),
                ExecutableFileId: run.Receipt.ExecutableFileId!.Value.ToString("x32", CultureInfo.InvariantCulture),
                ExecutableSize: run.Receipt.ExecutableSize),
            EventRegistry.Decode(launched.Type, launched.SchemaVersion, launched.Payload.Span));
        Assert.Equal(
            new ContainmentExited(run.Receipt.Pid, 7, TimedOut: false, run.Exit.PeakJobMemoryBytes, run.Exit.TotalProcesses),
            EventRegistry.Decode(exited.Type, exited.SchemaVersion, exited.Payload.Span));
        Assert.Equal(launched.Id, exited.CausationId);
        Assert.Equal(7, run.Exit.ExitCode);
    }
}
