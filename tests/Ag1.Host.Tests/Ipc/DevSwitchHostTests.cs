using Ag1.Contracts.Events;
using Ag1.Contracts.Ipc;
using Ag1.Host.Pipes;
using Ag1.Host.Tests.Support;

namespace Ag1.Host.Tests.Ipc;

/// <summary>
/// A Host serving the user's own default data directory, here a stand-in in the test's own folder reached through a junction, acts
/// as if <c>AG1S_DEV_HEADLESS_OWNER</c> and <c>AG1S_DEV_HEADLESS_AUTO_APPROVE</c> were unset, and says so once in its log; a Host
/// serving another directory, as AG1-dev's supervised runner does, keeps both.
/// </summary>
public sealed class DevSwitchHostTests
{
    private const string Ignored = "AG1S_DEV_HEADLESS_OWNER and AG1S_DEV_HEADLESS_AUTO_APPROVE set to 1 and ignored: this Host serves the user's own default data directory";

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public void Without_a_data_directory_of_its_own_a_Host_serves_the_default_and_honours_neither_switch()
    {
        using StandInProfile profile = StandInProfile.Create();

        HostOptions plain = HostOptions.FromEnvironment(Variables(dataDirectory: null), profile.LocalApplicationData);
        HostOptions elsewhere = HostOptions.FromEnvironment(Variables(profile.Elsewhere()), profile.LocalApplicationData);
        HostOptions unset = HostOptions.FromEnvironment(static _ => null, profile.LocalApplicationData);

        Assert.Equal(profile.DefaultDirectory, plain.DataDirectory);
        Assert.Equal((false, false, "AG1S_DEV_HEADLESS_OWNER and AG1S_DEV_HEADLESS_AUTO_APPROVE"), (plain.DevHeadlessOwner, plain.DevAutoApprove, plain.DevIgnored));
        Assert.Equal((true, true, (string?)null), (elsewhere.DevHeadlessOwner, elsewhere.DevAutoApprove, elsewhere.DevIgnored));
        Assert.Equal((false, false, (string?)null), (unset.DevHeadlessOwner, unset.DevAutoApprove, unset.DevIgnored));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task An_installed_client_without_a_console_window_is_an_owner_only_away_from_the_default_directory(bool servesDefault)
    {
        // The installation's ag1s.exe is a hard link to this test process's image, as in RolesTests; the console helper is a file that
        // is not there, so the client is never seen to have a console window.
        using StandInProfile profile = StandInProfile.Create();
        HostOptions options = OptionsFor(profile, servesDefault);
        string installation = Directory.CreateDirectory(Path.Combine(AppContext.BaseDirectory, $"devswitch-{Environment.ProcessId}-{servesDefault}")).FullName;
        try
        {
            HardLink(Path.Combine(installation, HostEnvironment.CliExecutable), Environment.ProcessPath!);
            using InstalledClientVerifier verifier = InstalledClientVerifier.For(options with { InstallDirectory = installation }, Path.Combine(installation, "no-such-helper.exe"));
            await using HostBench bench = await HostBench.StartAsync(verifier, environment: options);

            TestClient client = await bench.ConnectAsync(IpcProtocol.OwnerRole);

            Assert.True(verifier.HoldsInstalledClient);
            Assert.Equal(servesDefault ? IpcProtocol.AutomationRole : IpcProtocol.OwnerRole, (await client.StatusAsync()).Role);
        }
        finally
        {
            Directory.Delete(installation, recursive: true);
        }
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task A_host_control_question_is_asked_of_the_owner_on_the_default_directory_and_granted_unasked_only_elsewhere(bool servesDefault)
    {
        using StandInProfile profile = StandInProfile.Create();
        HostOptions options = OptionsFor(profile, servesDefault);
        await using HostBench bench = await HostBench.StartAsync(environment: options);
        TestClient owner = await bench.ConnectAsync();

        await owner.SetModeAsync("locked-down");

        Assert.Equal(servesDefault ? 1 : 0, owner.ControlQuestions.Count);
        Assert.Single((await bench.EventsAsync()).OfType<ApprovalGranted>());
        await bench.StopAsync();
        string[] log = await File.ReadAllLinesAsync(Path.Combine(HostEnvironment.LogDirectory(options.DataDirectory), HostEnvironment.LogFileName), Ct);
        Assert.Equal(servesDefault ? 1 : 0, log.Count(static line => line.Contains(Ignored, StringComparison.Ordinal)));
    }

    /// <summary>
    /// The options of a Host with both switches on, serving the stand-in's default directory through a junction, which has a pipe
    /// of its own as the default spelled otherwise would; or serving a directory beside it.
    /// </summary>
    private static HostOptions OptionsFor(StandInProfile profile, bool servesDefault) =>
        HostOptions.FromEnvironment(Variables(servesDefault ? profile.Junction("default-by-junction", profile.DefaultDirectory) : profile.Elsewhere()), profile.LocalApplicationData);

    private static Func<string, string?> Variables(string? dataDirectory) => name => name switch
    {
        HostEnvironment.DataDirectoryVariable => dataDirectory,
        HostEnvironment.DevHeadlessOwnerVariable or HostEnvironment.DevAutoApproveVariable => "1",
        _ => null,
    };

    private static void HardLink(string link, string target)
    {
        var start = new System.Diagnostics.ProcessStartInfo("cmd.exe", ["/c", "mklink", "/H", link, target]) { CreateNoWindow = true, UseShellExecute = false, RedirectStandardOutput = true, RedirectStandardError = true };
        using System.Diagnostics.Process process = System.Diagnostics.Process.Start(start)!;
        process.WaitForExit();
        Assert.True(process.ExitCode == 0, $"mklink /H failed: {process.StandardError.ReadToEnd()}");
    }
}
