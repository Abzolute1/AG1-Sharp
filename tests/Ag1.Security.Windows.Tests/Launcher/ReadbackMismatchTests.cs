using Ag1.Contracts.Events;
using Ag1.Domain.Containment;
using Ag1.Domain.Errors;
using Ag1.Domain.Ports;
using Ag1.Domain.Primitives;
using Ag1.Journal;
using Ag1.Security.Windows.Tests.Support;

namespace Ag1.Security.Windows.Tests.Launcher;

/// <summary>
/// Design spec AC-2.03, second half: when what the operating system reports back differs from what was asked
/// for, the launch fails with the specific containment error, and a child that already exists is terminated
/// without ever having been resumed.
/// </summary>
public sealed class ReadbackMismatchTests
{
    public static TheoryData<string, int> LimitVariants
    {
        get
        {
            var data = new TheoryData<string, int>();
            foreach (string variant in (string[])["memory", "processes", "flags", "ui", "cpu"])
            {
                data.Add(variant, 1);
                data.Add(variant, 2);
            }

            return data;
        }
    }

    public static TheoryData<string> TokenVariants => ["capabilityMissing", "capabilityExtra", "notAppContainer", "otherContainer", "notInJob", "elevated"];

    [Theory]
    [MemberData(nameof(LimitVariants))]
    public async Task Altered_job_limits_fail_the_launch_before_the_child_runs(string variant, int atReadback)
    {
        var native = new InterceptingNative { AlterLimitsAtQuery = atReadback, AlterLimits = limits => AlterLimits(limits, variant) };
        await using ContainmentFixture fixture = await ContainmentFixture.CreateAsync();
        WorkspaceGrant grant = await fixture.GrantWorkspaceAsync();
        var launcher = new Launching.AppContainerLauncher(fixture.Options, fixture.Record, fixture.Journal.Clock, native);

        ContainmentException error = await Assert.ThrowsAsync<ContainmentException>(
            async () => await launcher.LaunchAsync(ContainmentFixture.Request(grant, ContainmentTier.Write, fixture.NewSession(), "cmd.exe", "/c", "ver"), TestContext.Current.CancellationToken));

        Assert.Equal(ErrorCodes.ContainmentReadbackMismatch, error.Code);
        Assert.Equal(ErrorClass.Containment, error.Class);
        Assert.Equal(atReadback - 1, native.Created);
        await RequireNothingRanAsync(fixture, grant, native);
    }

    [Theory]
    [MemberData(nameof(TokenVariants))]
    public async Task An_altered_token_fails_the_launch_and_the_suspended_child_is_terminated(string variant)
    {
        var native = new InterceptingNative { AlterToken = facts => AlterToken(facts, variant) };
        await using ContainmentFixture fixture = await ContainmentFixture.CreateAsync();
        WorkspaceGrant grant = await fixture.GrantWorkspaceAsync();
        var launcher = new Launching.AppContainerLauncher(fixture.Options, fixture.Record, fixture.Journal.Clock, native);

        ContainmentException error = await Assert.ThrowsAsync<ContainmentException>(
            async () => await launcher.LaunchAsync(ContainmentFixture.Request(grant, ContainmentTier.Write, fixture.NewSession(), "cmd.exe", "/c", "ver"), TestContext.Current.CancellationToken));

        Assert.Equal(ErrorCodes.ContainmentVerificationFailed, error.Code);
        Assert.Equal(1, native.Created);
        await RequireNothingRanAsync(fixture, grant, native);
    }

    [Fact]
    public async Task A_launch_that_cannot_be_journaled_never_runs()
    {
        var native = new InterceptingNative();
        await using ContainmentFixture fixture = await ContainmentFixture.CreateAsync();
        WorkspaceGrant grant = await fixture.GrantWorkspaceAsync();
        var launcher = new Launching.AppContainerLauncher(fixture.Options, fixture.Record, fixture.Journal.Clock, native);
        using var cancelled = new CancellationTokenSource();
        native.BeforeCreate = _ => cancelled.Cancel();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(
            async () => await launcher.LaunchAsync(ContainmentFixture.Request(grant, ContainmentTier.Write, fixture.NewSession(), "cmd.exe", "/c", "ver"), cancelled.Token));

        Assert.Equal(1, native.Created);
        await RequireNothingRanAsync(fixture, grant, native);
    }

    private static JobLimits AlterLimits(JobLimits limits, string variant) => variant switch
    {
        "memory" => limits with { JobMemoryBytes = limits.JobMemoryBytes + 4096 },
        "processes" => limits with { ActiveProcesses = limits.ActiveProcesses + 1 },
        "flags" => limits with { LimitFlags = limits.LimitFlags & ~0x2000u },
        "ui" => limits with { UiRestrictions = 0x7F },
        _ => limits with { CpuRate = 10_000 },
    };

    private static TokenFacts AlterToken(TokenFacts facts, string variant) => variant switch
    {
        "capabilityMissing" => facts with { CapabilitySids = [.. facts.CapabilitySids.Skip(1)] },
        "capabilityExtra" => facts with { CapabilitySids = [.. facts.CapabilitySids, "S-1-15-3-9999"] },
        "notAppContainer" => facts with { IsAppContainer = false },
        "otherContainer" => facts with { ContainerSid = "S-1-15-2-1" },
        "notInJob" => facts with { InJob = false },
        _ => facts with { IsElevated = true },
    };

    /// <summary>The child, if one was created, is gone; it was never resumed; and the journal has no launch.</summary>
    private static async Task RequireNothingRanAsync(ContainmentFixture fixture, WorkspaceGrant grant, InterceptingNative native)
    {
        Assert.Equal(0, native.Resumed);
        if (native.Pid is { } pid)
        {
            Assert.True(native.JobsTerminated >= 1);
            Assert.True(Processes.WaitUntilGone(pid, TimeSpan.FromSeconds(2)), $"the suspended child {pid} survived the failed launch");
        }

        await using JournalReader reader = fixture.Journal.OpenReader();
        IReadOnlyList<JournalEvent> events = await reader.ReadStreamAsync(StreamId.ForWorkspace(grant.WorkspaceId), new StreamVersion(0), JournalReader.MaxPageSize, TestContext.Current.CancellationToken);

        // The only launches on the stream are the two of the grant's own verification.
        Assert.Equal(2, events.Count(static e => string.Equals(e.Type, EventTypes.ContainmentLaunched, StringComparison.Ordinal)));
    }
}
