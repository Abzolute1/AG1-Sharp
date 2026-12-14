using System.Diagnostics;
using Ag1.Domain.Containment;
using Ag1.Security.Windows.Tests.Support;

namespace Ag1.Security.Windows.Tests.Launcher;

/// <summary>
/// Design spec AC-2.02: with every job limit applied, the ordinary tools still start inside the read-only and
/// the write tier and exit 0.
/// </summary>
public sealed class PositiveControlsTests
{
    [Theory]
    [InlineData(ContainmentTier.ReadOnly)]
    [InlineData(ContainmentTier.Write)]
    public async Task Cmd_starts_and_reports_the_windows_version(ContainmentTier tier)
    {
        await using ContainmentFixture fixture = await ContainmentFixture.CreateAsync();
        WorkspaceGrant grant = await fixture.GrantWorkspaceAsync();

        RunResult run = await fixture.RunAsync(ContainmentFixture.Request(grant, tier, fixture.NewSession(), "cmd.exe", "/c", "ver"));

        Assert.True(run.Exit.ExitCode == 0, run.Error);
        Assert.False(run.Exit.TimedOut);
        Assert.Contains("Microsoft Windows", run.Output, StringComparison.Ordinal);
        Assert.True(run.Exit.TotalProcesses >= 1);
        Assert.True(run.Exit.PeakJobMemoryBytes > 0);
    }

    [Theory]
    [InlineData(ContainmentTier.ReadOnly)]
    [InlineData(ContainmentTier.Write)]
    public async Task Windows_powershell_starts_and_exits_zero(ContainmentTier tier)
    {
        await using ContainmentFixture fixture = await ContainmentFixture.CreateAsync();
        WorkspaceGrant grant = await fixture.GrantWorkspaceAsync();

        RunResult run = await fixture.RunAsync(ContainmentFixture.Request(grant, tier, fixture.NewSession(), "powershell.exe", "-NoProfile", "-Command", "exit 0"));

        Assert.True(run.Exit.ExitCode == 0, run.Error);
    }

    [Theory]
    [InlineData(ContainmentTier.ReadOnly)]
    [InlineData(ContainmentTier.Write)]
    public async Task Git_reports_its_version_and_the_status_of_a_granted_repository(ContainmentTier tier)
    {
        await using ContainmentFixture fixture = await ContainmentFixture.CreateAsync();
        WorkspaceGrant grant = await fixture.GrantWorkspaceAsync();
        await InitializeRepositoryAsync(grant.RootPath);
        await File.WriteAllTextAsync(Path.Combine(grant.RootPath, "untracked.txt"), "x", TestContext.Current.CancellationToken);

        RunResult version = await fixture.RunAsync(ContainmentFixture.Request(grant, tier, fixture.NewSession(), "git.exe", "--version"));
        RunResult status = await fixture.RunAsync(ContainmentFixture.Request(grant, tier, fixture.NewSession(), "git.exe", "-C", grant.RootPath, "status", "--porcelain"));

        Assert.True(version.Exit.ExitCode == 0, version.Error);
        Assert.StartsWith("git version", version.Output, StringComparison.Ordinal);
        Assert.True(status.Exit.ExitCode == 0, status.Error);
        Assert.Contains("untracked.txt", status.Output, StringComparison.Ordinal);
    }

    /// <summary>Makes the workspace a repository, as the user would, outside any container.</summary>
    private static async Task InitializeRepositoryAsync(string directory)
    {
        var start = new ProcessStartInfo("git.exe", ["init", "--quiet", directory])
        {
            CreateNoWindow = true,
            UseShellExecute = false,
            RedirectStandardError = true,
        };
        using Process git = Process.Start(start)!;
        await git.WaitForExitAsync(TestContext.Current.CancellationToken);
        Assert.True(git.ExitCode == 0, await git.StandardError.ReadToEndAsync(TestContext.Current.CancellationToken));
    }
}
