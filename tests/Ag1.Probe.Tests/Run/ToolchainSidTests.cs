using System.Diagnostics;
using Ag1.Security.Windows.Grants;
using Ag1.Security.Windows.Tests.Support;

namespace Ag1.Probe.Tests.Run;

/// <summary>
/// <c>toolchain-sid</c> prints the SID the installation's <c>contained\</c> directory is readable for, which the gate
/// uses to give a published installation its entry (design spec revision 19, S-P3-32).
/// </summary>
public sealed class ToolchainSidTests
{
    [Fact]
    public async Task The_probe_prints_the_toolchain_capabilitys_sid()
    {
        var start = new ProcessStartInfo(ProbeToolchain.ProbePath, ["toolchain-sid"]) { RedirectStandardOutput = true, UseShellExecute = false, CreateNoWindow = true };
        using Process probe = Process.Start(start)!;
        string output = await probe.StandardOutput.ReadToEndAsync(TestContext.Current.CancellationToken);
        await probe.WaitForExitAsync(TestContext.Current.CancellationToken);

        Assert.Equal(0, probe.ExitCode);
        Assert.Equal(ContainedExecutables.Sid, output.Trim());
        Assert.StartsWith("S-1-15-3-1024-", output, StringComparison.Ordinal);
    }
}
