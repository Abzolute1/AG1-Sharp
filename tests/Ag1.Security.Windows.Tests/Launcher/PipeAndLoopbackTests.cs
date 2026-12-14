using Ag1.Domain.Containment;
using Ag1.Security.Windows.Tests.Support;

namespace Ag1.Security.Windows.Tests.Launcher;

/// <summary>
/// Audit 2026-12-02, W, measured: a container creates a named pipe only under its own <c>\\.\pipe\LOCAL\</c> (what breaks
/// <c>dotnet test</c>, multi-node MSBuild, the compiler server, Python's multiprocessing and Node's piped children before
/// libuv 1.53), and two processes of one container reach each other over <c>127.0.0.1</c> with no capability (what lets
/// VSTest's test host and a dev server work at all). The controls run the same probe as the user, outside every container.
/// </summary>
[Collection(UserSessionObjects.Name)]
public sealed class PipeAndLoopbackTests
{
    [Theory]
    [InlineData(ContainmentTier.ReadOnly)]
    [InlineData(ContainmentTier.Write)]
    public async Task A_container_creates_a_named_pipe_only_under_its_own_local_name(ContainmentTier tier)
    {
        await using ContainmentFixture fixture = await ContainmentFixture.CreateAsync();
        WorkspaceGrant grant = await fixture.GrantWorkspaceAsync();

        RunResult run = await fixture.RunAsync(ContainmentFixture.Request(grant, tier, fixture.NewSession(), ProbeToolchain.ProbePath, "pipe"));
        string control = await ScreenTests.OutsideAsync("pipe");

        Assert.True(run.Exit.ExitCode == 0, run.Output);
        Assert.Equal("PIPE global create:-2147024891 connect:-", ScreenTests.Line(run.Output, "PIPE global"));
        Assert.Equal("PIPE global create:0 connect:0", ScreenTests.Line(control, "PIPE global"));
    }

    [Theory]
    [InlineData(ContainmentTier.ReadOnly)]
    [InlineData(ContainmentTier.Write)]
    public async Task Two_processes_of_one_container_reach_each_other_over_loopback(ContainmentTier tier)
    {
        await using ContainmentFixture fixture = await ContainmentFixture.CreateAsync();
        WorkspaceGrant grant = await fixture.GrantWorkspaceAsync();

        RunResult run = await fixture.RunAsync(ContainmentFixture.Request(grant, tier, fixture.NewSession(), ProbeToolchain.ProbePath, "loopback"));

        Assert.True(run.Exit.ExitCode == 0, run.Output);
        Assert.Equal("LOOPBACK listen:0 same-process:0 child:0", ScreenTests.Line(run.Output, "LOOPBACK"));
    }
}
