using Ag1.Domain.Containment;
using Ag1.Domain.Errors;
using Ag1.Domain.Ids;
using Ag1.Domain.Ports;
using Ag1.Testing;
using Ag1.Testing.Containment;

namespace Ag1.Domain.Tests.Containment;

/// <summary>
/// The deterministic doubles of the containment ports (design spec §5.4) behave like the ports they stand
/// for in everything a caller can depend on.
/// </summary>
public sealed class ContainmentDoublesTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task The_recording_launcher_records_each_request_and_plays_its_script_in_order()
    {
        var ids = new SequentialIdSource(1);
        var request = new LaunchRequest(ContainmentTier.Write, WorkspaceId.New(ids), SessionId.New(ids), "git.exe", ["status"], TimeoutMs: 1_000, new ResourceCaps(1L << 20, 4));
        RecordingLauncher launcher = new RecordingLauncher()
            .Then(new ScriptedRun(ExitCode: 3, Output: "out", Error: "err"))
            .ThenFail(new ContainmentException(ErrorCodes.ExecutableNotFound, "no such executable"));

        IContainedProcess first = await launcher.LaunchAsync(request, Ct);
        ContainmentException refused = await Assert.ThrowsAsync<ContainmentException>(async () => await launcher.LaunchAsync(request, Ct));
        IContainedProcess unscripted = await launcher.LaunchAsync(request with { Tier = ContainmentTier.HostControl, ResourceCaps = null }, Ct);
        await first.StandardInput.WriteAsync("typed"u8.ToArray(), Ct);
        using var output = new StreamReader(first.StandardOutput);
        using var error = new StreamReader(first.StandardError);

        Assert.Equal(new ContainedExit(3, TimedOut: false, 0, 1), await first.Completion);
        Assert.Equal("out", await output.ReadToEndAsync(Ct));
        Assert.Equal("err", await error.ReadToEndAsync(Ct));
        Assert.Equal(ErrorCodes.ExecutableNotFound, refused.Code);
        Assert.Equal(0, (await unscripted.Completion).ExitCode);
        Assert.Equal(2, launcher.Launched.Count);
        Assert.Equal(request, launcher.Launched[0].Request);
        Assert.Equal("typed", launcher.Launched[0].WrittenInput);
        Assert.Equal([1, 2], launcher.Launched.Select(static process => process.Receipt.Pid));
        Assert.Equal(JobLimits.For(request.ResourceCaps!), first.Receipt.JobLimitsReadBack);
        Assert.True(first.Receipt.TokenFacts is { IsAppContainer: true, InJob: true, IsElevated: false });
        Assert.Equal(JobLimits.For(ResourceCaps.DefaultFor(ContainmentTier.HostControl)), unscripted.Receipt.JobLimitsReadBack);
        Assert.False(unscripted.Receipt.TokenFacts.IsAppContainer);
        Assert.Equal("git.exe", first.Receipt.ExecutablePath);
        Assert.False(launcher.Launched[0].Disposed);
        await first.DisposeAsync();
        Assert.True(launcher.Launched[0].Disposed);
        using var cancelled = new CancellationTokenSource();
        await cancelled.CancelAsync();
        await Assert.ThrowsAsync<OperationCanceledException>(async () => await launcher.LaunchAsync(request, cancelled.Token));
    }

    [Fact]
    public async Task The_in_memory_grant_store_grants_once_refuses_overlap_and_revokes_only_what_it_granted()
    {
        var store = new InMemoryGrantStore(new SequentialIdSource(1));

        WorkspaceGrant repo = await store.GrantAsync(@"C:\work\repo\", Ct);
        WorkspaceGrant other = await store.GrantAsync(@"C:\work\other", Ct);
        ToolchainGrant tools = await store.GrantToolchainAsync(repo.WorkspaceId, @"D:\tools", Ct);

        Assert.Equal(@"C:\work\repo", repo.RootPath);
        Assert.Equal(CapabilityNames.Profile(repo.WorkspaceId), repo.ProfileName);
        Assert.NotEqual(repo.ReadSid, repo.WriteSid, StringComparer.Ordinal);
        Assert.NotEqual(repo.ReadSid, other.ReadSid, StringComparer.Ordinal);
        Assert.Equal(repo, await store.FindAsync(repo.WorkspaceId, Ct));
        Assert.Equal([repo, other], await store.ListAsync(Ct));
        Assert.Equal([tools], await store.ListToolchainsAsync(Ct));
        foreach (string overlapping in (string[])[@"C:\work\repo", @"c:\WORK\repo\src", @"C:\work", @"D:\tools\bin"])
        {
            GrantRefusedException refused = await Assert.ThrowsAsync<GrantRefusedException>(async () => await store.GrantAsync(overlapping, Ct));
            Assert.Equal(GrantRefusal.OverlapsExistingGrant, refused.Reason);
        }

        Assert.Equal(GrantRefusal.NotADirectory, (await Assert.ThrowsAsync<GrantRefusedException>(async () => await store.GrantAsync("relative", Ct))).Reason);
        Assert.Equal(GrantRefusal.OverlapsExistingGrant, (await Assert.ThrowsAsync<GrantRefusedException>(async () => await store.GrantToolchainAsync(repo.WorkspaceId, @"C:\work\repo\tools", Ct))).Reason);

        await store.RevokeAsync(repo.WorkspaceId, Ct);
        await store.RevokeToolchainAsync(@"D:\tools\", Ct);

        Assert.Null(await store.FindAsync(repo.WorkspaceId, Ct));
        Assert.Equal([other], await store.ListAsync(Ct));
        Assert.Empty(await store.ListToolchainsAsync(Ct));
        Assert.Equal(ErrorCodes.GrantNotFound, (await Assert.ThrowsAsync<ContainmentException>(async () => await store.RevokeAsync(repo.WorkspaceId, Ct))).Code);
        Assert.Equal(ErrorCodes.GrantNotFound, (await Assert.ThrowsAsync<ContainmentException>(async () => await store.RevokeToolchainAsync(@"D:\tools", Ct))).Code);
        Assert.Equal(@"C:\work\repo\src", (await store.GrantAsync(@"C:\work\repo\src", Ct)).RootPath);
    }
}
