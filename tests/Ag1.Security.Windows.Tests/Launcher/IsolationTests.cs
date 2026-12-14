using System.Diagnostics;
using Ag1.Domain.Containment;
using Ag1.Domain.Errors;
using Ag1.Domain.Ports;
using Ag1.Domain.Primitives;
using Ag1.Journal;
using Ag1.Security.Windows.Network;
using Ag1.Security.Windows.Profiles;
using Ag1.Security.Windows.Tests.Support;

namespace Ag1.Security.Windows.Tests.Launcher;

/// <summary>
/// Design spec revision 32 (row S-P2-05, AC-2.22): a container that Windows exempts from loopback isolation
/// reaches this machine's own network services, which no tier may (N2). The launcher reads the exemptions at every
/// launch of an AppContainer tier and refuses, before anything is created, when the workspace's container is among
/// them or when Windows does not say.
/// </summary>
public sealed class IsolationTests
{
    private const string OtherContainer = "S-1-15-2-1111111111-2222222222-3333333333-444444444-555555555-666666666-777777777";

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Theory]
    [InlineData(ContainmentTier.ReadOnly)]
    [InlineData(ContainmentTier.Write)]
    [InlineData(ContainmentTier.WriteNet)]
    public async Task A_container_that_Windows_exempts_from_loopback_isolation_is_not_launched(ContainmentTier tier)
    {
        var networks = new FixedNetworks(new NetworkClasses(Public: 0, Private: 1, Domain: 0));
        var native = new InterceptingNative();
        await using ContainmentFixture fixture = await ContainmentFixture.CreateAsync(native, networks);
        WorkspaceGrant grant = await fixture.GrantWorkspaceAsync();
        int created = native.Created;
        int events = await WorkspaceEventsAsync(fixture, grant);
        string profile = await fixture.ProfileOfAsync(grant, tier);
        networks.Exempt = [OtherContainer, AppContainerProfile.SidOf(profile).ToLowerInvariant()];

        ContainmentException refused = await RefusedAsync(fixture, ContainmentFixture.Request(grant, tier, fixture.NewSession(), "cmd.exe", "/c", "ver"));

        Assert.Equal(ErrorCodes.ContainmentVerificationFailed, refused.Code);
        Assert.Contains($"CheckNetIsolation LoopbackExempt -d -n={profile}", refused.Message, StringComparison.Ordinal);
        Assert.Equal(created, native.Created);
        Assert.Equal(events, await WorkspaceEventsAsync(fixture, grant));
    }

    [Theory]
    [InlineData(ContainmentTier.ReadOnly)]
    [InlineData(ContainmentTier.Write)]
    [InlineData(ContainmentTier.WriteNet)]
    public async Task When_Windows_does_not_say_which_containers_are_exempt_nothing_contained_is_launched(ContainmentTier tier)
    {
        var networks = new FixedNetworks(new NetworkClasses(Public: 0, Private: 1, Domain: 0));
        var native = new InterceptingNative();
        await using ContainmentFixture fixture = await ContainmentFixture.CreateAsync(native, networks);
        WorkspaceGrant grant = await fixture.GrantWorkspaceAsync();
        int created = native.Created;
        networks.Exempt = null;

        ContainmentException refused = await RefusedAsync(fixture, ContainmentFixture.Request(grant, tier, fixture.NewSession(), "cmd.exe", "/c", "ver"));

        Assert.Equal(ErrorCodes.ContainmentVerificationFailed, refused.Code);
        Assert.Equal(created, native.Created);
    }

    [Fact]
    public async Task Another_containers_exemption_stops_no_launch()
    {
        var networks = new FixedNetworks(new NetworkClasses(Public: 0, Private: 1, Domain: 0));
        await using ContainmentFixture fixture = await ContainmentFixture.CreateAsync(networks: networks);
        WorkspaceGrant grant = await fixture.GrantWorkspaceAsync();
        networks.Exempt = [OtherContainer];
        int asked = networks.ExemptionsAsked;

        RunResult contained = await fixture.RunAsync(ContainmentFixture.Request(grant, ContainmentTier.Write, fixture.NewSession(), "cmd.exe", "/c", "ver"));

        Assert.True(contained.Exit.ExitCode == 0, contained.Error);

        // The contained launch asked once. (The host-control tier, which has no container, is not launched: audit 2026-12-02, C11.)
        Assert.Equal(asked + 1, networks.ExemptionsAsked);
    }

    [Fact]
    public async Task A_grant_is_refused_and_undone_when_Windows_does_not_say_which_containers_are_exempt()
    {
        // Grant verification launches the probe in T1 and T2 through the same launcher (S-P2-31).
        var networks = new FixedNetworks(new NetworkClasses(Public: 0, Private: 1, Domain: 0)) { Exempt = null };
        await using ContainmentFixture fixture = await ContainmentFixture.CreateAsync(networks: networks);

        ContainmentException refused = await Assert.ThrowsAsync<ContainmentException>(async () => await fixture.GrantWorkspaceAsync());

        Assert.Equal(ErrorCodes.ContainmentVerificationFailed, refused.Code);
        Assert.Empty(await fixture.Store.ListAsync(Ct));
    }

    [Fact]
    public async Task Windows_says_which_containers_are_exempt_and_exempts_none_of_ours()
    {
        await using ContainmentFixture fixture = await ContainmentFixture.CreateAsync();
        WorkspaceGrant grant = await fixture.GrantWorkspaceAsync();

        IReadOnlyCollection<string>? exempt = new Win32NetworkClassifier().LoopbackExemptContainers();

        Assert.NotNull(exempt);
        Assert.All(exempt, static sid => Assert.StartsWith("S-1-15-2-", sid, StringComparison.OrdinalIgnoreCase));
        Assert.Empty((await fixture.OwnedProfilesAsync(grant.WorkspaceId)).Select(AppContainerProfile.SidOf).Intersect(exempt, StringComparer.OrdinalIgnoreCase));
        TestContext.Current.TestOutputHelper?.WriteLine($"{exempt.Count} container(s) are exempt from loopback isolation on this machine.");
    }

    /// <summary>
    /// The launch, which must be refused. A launch that goes ahead all the same is ended and disposed before the
    /// test fails, so that a regression fails this test without leaving a profile or a process behind.
    /// </summary>
    private static async Task<ContainmentException> RefusedAsync(ContainmentFixture fixture, LaunchRequest request)
    {
        try
        {
            IContainedProcess launched = await fixture.Launcher.LaunchAsync(request, Ct);
            await launched.DisposeAsync();
        }
        catch (ContainmentException refused)
        {
            return refused;
        }

        Assert.Fail("The launch was not refused; its process was ended.");
        throw new UnreachableException();
    }

    private static async Task<int> WorkspaceEventsAsync(ContainmentFixture fixture, WorkspaceGrant grant)
    {
        await using JournalReader reader = fixture.Journal.OpenReader();
        return (await reader.ReadStreamAsync(StreamId.ForWorkspace(grant.WorkspaceId), new StreamVersion(0), JournalReader.MaxPageSize, Ct)).Count;
    }
}
