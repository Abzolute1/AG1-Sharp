using Ag1.Domain.Containment;
using Ag1.Domain.Errors;
using Ag1.Domain.Ids;
using Ag1.Domain.Ports;
using Ag1.Security.Windows.Grants;
using Ag1.Security.Windows.Launching;
using Ag1.Security.Windows.Profiles;
using Ag1.Security.Windows.Tests.Support;
using Ag1.Testing.Manifest;

namespace Ag1.Security.Windows.Tests.Launcher;

/// <summary>
/// When Windows answers that it has no resources left (error 1450) as a contained process is created, the launcher tries a few
/// more times with waits on its clock, then fails with its own error code and words a user can act on; nothing runs and nothing is
/// left. The failure is made by the native seam, so these tests need no exhausted machine and consume no AppContainer entry: the
/// grant is recorded in the journal as verified instead of being verified by a contained probe.
/// </summary>
public sealed class ResourceExhaustionTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public void Error_1450_becomes_its_own_code_and_plain_words_and_any_other_error_stays_as_it_was()
    {
        ContainmentException exhausted = SystemResources.Failure(ErrorCodes.ContainmentSetupFailed, "CreateProcessW", 1450);
        ContainmentException other = SystemResources.Failure(ErrorCodes.ContainmentSetupFailed, "CreateProcessW", 5);

        Assert.Equal(ErrorCodes.ContainmentResourcesExhausted, exhausted.Code);
        Assert.Equal(ErrorClass.Capacity, exhausted.Code.Class);
        Assert.StartsWith("Windows has no room left to start another sandboxed process, so nothing was run.", exhausted.Message, StringComparison.Ordinal);
        Assert.Contains("closing other AG1 Sharp windows", exhausted.Message, StringComparison.Ordinal);
        Assert.Contains("signing out of Windows or restarting it", exhausted.Message, StringComparison.Ordinal);
        Assert.True(SystemResources.IsExhausted(exhausted));
        Assert.Equal(ErrorCodes.ContainmentSetupFailed, other.Code);
        Assert.Equal("CreateProcessW failed with error 5 (0x00000005).", other.Message);
        Assert.False(SystemResources.IsExhausted(other));
    }

    [Fact]
    public async Task A_launch_refused_for_resources_every_time_waits_three_times_then_fails_plainly_and_starts_nothing()
    {
        var native = new InterceptingNative { RefuseForResources = int.MaxValue };
        await using ContainmentFixture fixture = await ContainmentFixture.CreateAsync(native);
        var clock = new WatchedClock(fixture.Journal.Clock);
        var launcher = new AppContainerLauncher(fixture.Options, fixture.Record, fixture.Journal.Clock, native) { RetryClock = clock };
        WorkspaceGrant grant = await RecordedGrantAsync(fixture);
        try
        {
            Task<IContainedProcess> launch = launcher.LaunchAsync(ContainmentFixture.Request(grant, ContainmentTier.Write, fixture.NewSession(), "cmd.exe", "/c", "ver"), Ct).AsTask();

            foreach (TimeSpan expected in SystemResources.RetryDelays)
            {
                Assert.Equal(expected, await clock.NextOrNoneAsync(launch));
                Assert.False(launch.IsCompleted);
                clock.Clock.Advance(expected);
            }

            ContainmentException error = await Assert.ThrowsAsync<ContainmentException>(() => launch);
            Assert.Null(await clock.NextOrNoneAsync(launch));
            Assert.Equal(ErrorCodes.ContainmentResourcesExhausted, error.Code);
            Assert.StartsWith("Windows has no room left to start another sandboxed process, so nothing was run.", error.Message, StringComparison.Ordinal);
            Assert.Equal(1 + SystemResources.RetryDelays.Count, native.RefusedForResources);
            Assert.Equal(0, native.Created);
            Assert.Equal(0, native.Resumed);
        }
        finally
        {
            native.RefuseForResources = 0;
            await fixture.Store.RevokeAsync(grant.WorkspaceId, CancellationToken.None);
        }
    }

    [Fact]
    public async Task A_launch_refused_for_resources_twice_starts_on_the_third_attempt()
    {
        var native = new InterceptingNative { RefuseForResources = 2 };
        await using ContainmentFixture fixture = await ContainmentFixture.CreateAsync(native);
        var clock = new WatchedClock(fixture.Journal.Clock);
        var launcher = new AppContainerLauncher(fixture.Options, fixture.Record, fixture.Journal.Clock, native) { RetryClock = clock };
        WorkspaceGrant grant = await RecordedGrantAsync(fixture);
        try
        {
            Task<IContainedProcess> launch = launcher.LaunchAsync(ContainmentFixture.Request(grant, ContainmentTier.Write, fixture.NewSession(), ProbeToolchain.ProbePath, "hang"), Ct).AsTask();
            foreach (TimeSpan expected in SystemResources.RetryDelays.Take(2))
            {
                Assert.Equal(expected, await clock.NextOrNoneAsync(launch));
                clock.Clock.Advance(expected);
            }

            // No third wait: the third attempt is the one Windows itself answers.
            Assert.Null(await clock.NextOrNoneAsync(launch));
            await using IContainedProcess process = await launch;
            Assert.Equal(2, native.RefusedForResources);
            Assert.Equal(1, native.Created);
            Assert.Equal(1, native.Resumed);
        }
        finally
        {
            await fixture.Store.RevokeAsync(grant.WorkspaceId, CancellationToken.None);
        }
    }

    /// <summary>
    /// A grant of a fresh folder recorded in the journal as applied and verified, with the folder's real access list, so a launch
    /// finds it; its profiles are named in the test manifest first and deleted by the revoke, as a real grant's are.
    /// </summary>
    private static async Task<WorkspaceGrant> RecordedGrantAsync(ContainmentFixture fixture)
    {
        WorkspaceId id = WorkspaceId.New(fixture.Journal.Ids);
        string root = fixture.NewDirectory("workspace");
        var grant = new WorkspaceGrant(
            id,
            root,
            0,
            0,
            CapabilitySids.Derive(CapabilityNames.WorkspaceRead(id)),
            CapabilitySids.Derive(CapabilityNames.WorkspaceWrite(id)),
            CapabilityNames.Profile(id),
            DirectoryAcl.ReadSddl(root));
        TestManifest.CreatingProfiles(await fixture.OwnedProfilesAsync(id));
        await fixture.Record.WorkspaceGrantedAsync(grant, [], 0, consumption: null, Ct);
        await fixture.Record.WorkspaceVerifiedAsync(grant, Ct);
        return grant;
    }
}
