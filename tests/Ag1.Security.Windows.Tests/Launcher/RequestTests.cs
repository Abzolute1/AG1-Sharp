using Ag1.Domain.Containment;
using Ag1.Domain.Errors;
using Ag1.Domain.Ids;
using Ag1.Security.Windows.Launching;
using Ag1.Security.Windows.Profiles;
using Ag1.Security.Windows.Tests.Support;

namespace Ag1.Security.Windows.Tests.Launcher;

/// <summary>What a launch refuses before it asks the operating system for anything.</summary>
public sealed class RequestTests
{
    private const long Gibibyte = 1L << 30;

    [Fact]
    public async Task A_malformed_request_is_refused()
    {
        await using ContainmentFixture fixture = await ContainmentFixture.CreateAsync();
        WorkspaceGrant grant = await fixture.GrantWorkspaceAsync();
        LaunchRequest good = ContainmentFixture.Request(grant, ContainmentTier.ReadOnly, fixture.NewSession(), "cmd.exe", "/c", "ver");
        LaunchRequest[] malformed =
        [
            good with { Tier = ContainmentTier.None },
            good with { Tier = (ContainmentTier)9 },
            good with { TimeoutMs = 0 },
            good with { TimeoutMs = LaunchRequest.MaxTimeoutMs + 1 },
            good with { ResourceCaps = new ResourceCaps((2 * Gibibyte) + 1, 64) },
            good with { ResourceCaps = new ResourceCaps(2 * Gibibyte, 65) },
            good with { ResourceCaps = new ResourceCaps(0, 1) },
            good with { Executable = string.Empty },
            good with { Executable = "cmd\0.exe" },
            good with { Executable = @"sub\cmd.exe" },
            good with { Executable = @"\\server\share\cmd.exe" },
            good with { Arguments = ["/c", "a\0b"] },
            good with { Arguments = ["/c", new string('x', CommandLine.MaxLength)] },
        ];

        foreach (LaunchRequest request in malformed)
        {
            ContainmentException error = await Assert.ThrowsAsync<ContainmentException>(async () => await fixture.RunAsync(request));
            Assert.True(ErrorCodes.LaunchRequestInvalid == error.Code, $"{request}: {error.Code} {error.Message}");
            Assert.Equal(ErrorClass.Validation, error.Class);
        }
    }

    [Fact]
    public async Task A_workspace_without_an_active_grant_cannot_be_launched_into()
    {
        await using ContainmentFixture fixture = await ContainmentFixture.CreateAsync();
        WorkspaceGrant grant = await fixture.GrantWorkspaceAsync();
        LaunchRequest request = ContainmentFixture.Request(grant, ContainmentTier.ReadOnly, fixture.NewSession(), "cmd.exe", "/c", "ver");

        ContainmentException unknown = await Assert.ThrowsAsync<ContainmentException>(
            async () => await fixture.RunAsync(request with { WorkspaceId = new WorkspaceId(42) }));
        await fixture.Store.RevokeAsync(grant.WorkspaceId, TestContext.Current.CancellationToken);
        ContainmentException revoked = await Assert.ThrowsAsync<ContainmentException>(async () => await fixture.RunAsync(request));

        Assert.Equal(ErrorCodes.WorkspaceNotGranted, unknown.Code);
        Assert.Equal(ErrorCodes.WorkspaceNotGranted, revoked.Code);
        Assert.Equal(ErrorClass.Policy, revoked.Class);
    }

    [Fact]
    public async Task A_missing_profile_of_a_granted_workspace_is_created_again_by_the_launch()
    {
        // Audit 2026-12-02, C8: the container SID derives from the profile's name alone, so the profile created again is
        // the same container; a grant whose profile was deleted (by a cleanup, say) keeps working.
        await using ContainmentFixture fixture = await ContainmentFixture.CreateAsync();
        WorkspaceGrant grant = await fixture.GrantWorkspaceAsync();
        string profile = await fixture.ProfileOfAsync(grant, ContainmentTier.ReadOnly);
        string sid = AppContainerProfile.SidOf(profile);
        AppContainerProfile.Delete(profile);

        RunResult run = await fixture.RunAsync(ContainmentFixture.Request(grant, ContainmentTier.ReadOnly, fixture.NewSession(), "cmd.exe", "/c", "ver"));

        Assert.True(run.Exit.ExitCode == 0, run.Error);
        Assert.True(AppContainerProfile.Exists(profile));
        Assert.Equal(sid, run.Receipt.TokenFacts.ContainerSid, StringComparer.Ordinal);
    }

    /// <summary>
    /// Changed on 2026-12-03: T4 has a reviewed caller now (a command the user lets run with full rights), so it is launched, and
    /// the test keeps refusing what no tier has: a verifiers' container outside T2, T4's among them.
    /// </summary>
    [Fact]
    public async Task A_container_a_tier_does_not_have_is_refused_before_anything_is_created()
    {
        // Audit 2026-12-02, C11: only T2 has a verifiers' container.
        var native = new InterceptingNative();
        await using ContainmentFixture fixture = await ContainmentFixture.CreateAsync(native);
        WorkspaceGrant grant = await fixture.GrantWorkspaceAsync();
        int created = native.Created;
        LaunchRequest good = ContainmentFixture.Request(grant, ContainmentTier.ReadOnly, fixture.NewSession(), "cmd.exe", "/c", "ver");

        LaunchRequest[] refused =
        [
            good with { Tier = ContainmentTier.HostControl, Role = ContainerRole.Verifier },
            good with { Role = ContainerRole.Verifier },
            good with { Tier = ContainmentTier.WriteNet, Role = ContainerRole.Verifier },
            good with { Tier = ContainmentTier.Write, Role = (ContainerRole)2 },
        ];

        foreach (LaunchRequest request in refused)
        {
            ContainmentException error = await Assert.ThrowsAsync<ContainmentException>(async () => await fixture.RunAsync(request));
            Assert.True(ErrorCodes.LaunchRequestInvalid == error.Code, $"{request.Tier} {request.Role}: {error.Code} {error.Message}");
        }

        Assert.Equal(created, native.Created);
    }

    [Fact]
    public async Task An_executable_that_does_not_exist_anywhere_is_not_found()
    {
        await using ContainmentFixture fixture = await ContainmentFixture.CreateAsync();
        WorkspaceGrant grant = await fixture.GrantWorkspaceAsync();

        ContainmentException bare = await Assert.ThrowsAsync<ContainmentException>(
            async () => await fixture.RunAsync(ContainmentFixture.Request(grant, ContainmentTier.ReadOnly, fixture.NewSession(), "no-such-program.exe")));
        ContainmentException full = await Assert.ThrowsAsync<ContainmentException>(
            async () => await fixture.RunAsync(ContainmentFixture.Request(grant, ContainmentTier.ReadOnly, fixture.NewSession(), @"C:\no-such-directory\program.exe")));

        Assert.Equal(ErrorCodes.ExecutableNotFound, bare.Code);
        Assert.Equal(ErrorCodes.ExecutableNotFound, full.Code);
    }

    [Theory]
    [InlineData("plain", "plain")]
    [InlineData("", "\"\"")]
    [InlineData("two words", "\"two words\"")]
    [InlineData("tab\there", "\"tab\there\"")]
    [InlineData(@"C:\dir\file.txt", @"C:\dir\file.txt")]
    [InlineData(@"C:\dir with space\", "\"C:\\dir with space\\\\\"")]
    [InlineData("say \"hi\"", "\"say \\\"hi\\\"\"")]
    [InlineData("back\\\"slash", "\"back\\\\\\\"slash\"")]
    public void Arguments_are_quoted_so_the_child_receives_them_unchanged(string argument, string quoted)
    {
        Assert.Equal(@"C:\tool.exe " + quoted, CommandLine.Build(@"C:\tool.exe", [argument]), StringComparer.Ordinal);
    }
}
