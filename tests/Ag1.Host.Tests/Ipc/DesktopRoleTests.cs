using System.Diagnostics;
using Ag1.Contracts.Ipc;
using Ag1.Host.Pipes;
using Ag1.Host.Tests.Support;
using Ag1.Security.Windows.Tests.Support;

namespace Ag1.Host.Tests.Ipc;

/// <summary>
/// The owner rule for <c>ag1s-desktop.exe</c> (plan revision 82, design notes C27), through a real Host whose
/// installation's desktop is a hard link to this test process, as <c>RolesTests</c> does for <c>ag1s.exe</c>: an owner exactly
/// when it shows a window a person can see, and a copy of the same bytes never.
/// </summary>
[Trait("Screen", "Shows")]
public sealed class DesktopRoleTests
{
    [Theory]
    [InlineData(true, true)]
    [InlineData(true, false)]
    [InlineData(false, true)]
    public async Task The_installed_desktop_is_an_owner_exactly_when_it_shows_a_window_and_a_copy_never(bool sameFile, bool seen)
    {
        string installation = Directory.CreateDirectory(Path.Combine(AppContext.BaseDirectory, $"desktop-owner-{Environment.ProcessId}-{sameFile}-{seen}")).FullName;
        try
        {
            string desktop = Path.Combine(installation, HostEnvironment.DesktopExecutable);
            if (sameFile)
            {
                HardLink(desktop, Environment.ProcessPath!);
            }
            else
            {
                File.Copy(Environment.ProcessPath!, desktop);
            }

            using var verifier = new InstalledClientVerifier(installation, Environment.ProcessPath!);
            await using HostBench bench = await HostBench.StartAsync(verifier);
            using TestWindow window = TestWindow.Create(seen ? TestWindow.Visible : 0);

            TestClient client = await bench.ConnectAsync(IpcProtocol.OwnerRole);
            HostStatusBody status = await client.StatusAsync();

            Assert.True(verifier.HoldsDesktop);
            Assert.False(verifier.HoldsInstalledClient);
            string? reason = (sameFile, seen) switch
            {
                (false, _) => "the client is not the installed ag1s.exe or ag1s-desktop.exe beside the Host",
                (true, false) => "the desktop has no window a person can see",
                _ => null,
            };
            Assert.Equal((reason is null ? IpcProtocol.OwnerRole : IpcProtocol.AutomationRole, reason), (status.Role, status.RoleReason));
        }
        finally
        {
            Directory.Delete(installation, recursive: true);
        }
    }

    private static void HardLink(string link, string target)
    {
        var start = new ProcessStartInfo("cmd.exe", ["/c", "mklink", "/H", link, target]) { CreateNoWindow = true, UseShellExecute = false, RedirectStandardOutput = true, RedirectStandardError = true };
        using Process process = Process.Start(start)!;
        process.WaitForExit();
        Assert.True(process.ExitCode == 0, $"mklink /H failed: {process.StandardError.ReadToEnd()}");
    }
}
