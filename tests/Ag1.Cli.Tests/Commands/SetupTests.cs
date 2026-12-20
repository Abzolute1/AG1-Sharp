using Ag1.Cli.Hosting;
using Ag1.Cli.Setup;
using Ag1.Cli.Tests.Support;

namespace Ag1.Cli.Tests.Commands;

/// <summary>
/// <c>ag1s setup install|uninstall</c> (P8.4 contract 5; plan revision 123, design notes H2), against a fake
/// machine: real folders under a temporary root, the user's <c>PATH</c> and uninstall entry in memory, the desktop's shortcut
/// written as the desktop writes it. No test touches the real user's settings.
/// </summary>
public sealed class SetupTests : IDisposable
{
    private static readonly Dictionary<string, string> Payload = new(StringComparer.Ordinal)
    {
        ["ag1s.exe"] = "client",
        ["ag1s-host.exe"] = "host",
        ["ag1s-desktop.exe"] = "desktop",
        ["contained/ag1s-toolhost.exe"] = "tool host",
    };

    private readonly FakeSetupMachine _machine = new();

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private SetupLayout Layout => SetupLayout.For(_machine);

    public void Dispose() => _machine.Dispose();

    [Fact]
    public async Task Install_copies_the_verified_payload_adds_it_to_the_path_writes_its_entry_and_has_the_desktop_make_its_shortcut()
    {
        _machine.Release(Payload);

        (int exit, ScriptedTerminal terminal) = await RunAsync("setup", "install");

        Assert.Equal(0, exit);
        Assert.All(Payload, pair => Assert.Equal(pair.Value, File.ReadAllText(Path.Combine(Layout.InstallDirectory, pair.Key))));
        Assert.True(File.Exists(Path.Combine(Layout.InstallDirectory, SetupLayout.ManifestFile)));
        Assert.Equal(@"C:\Tools;%USERPROFILE%\bin;" + Layout.InstallDirectory, _machine.UserPath);
        Assert.Equal(
            (SetupLayout.DisplayName, "9.9.9", Layout.InstallDirectory, "\"" + Path.Combine(Layout.InstallDirectory, "ag1s.exe") + "\" setup uninstall", 1, 1),
            (_machine.Entry!["DisplayName"], _machine.Entry["DisplayVersion"], _machine.Entry["InstallLocation"], _machine.Entry["UninstallString"], _machine.Entry["NoModify"], _machine.Entry["NoRepair"]));
        (string desktop, IReadOnlyList<string> arguments) = Assert.Single(_machine.Runs);
        Assert.Equal(Path.Combine(Layout.InstallDirectory, "ag1s-desktop.exe"), desktop);
        Assert.Equal(["--setup-shortcut", Layout.ShortcutPath], arguments);
        Assert.True(File.Exists(Layout.ShortcutPath));
        Assert.Contains("Added it to your PATH", terminal.Output, StringComparison.Ordinal);
        // The entry is made on the staged copy, before the swap: a folder's own entries move with it when it is renamed into place.
        Assert.Equal([Path.Combine(Layout.StagingDirectory, "contained")], _machine.Contained);
        Assert.False(Directory.Exists(Layout.StagingDirectory));
    }

    [Fact]
    public async Task A_second_install_replaces_the_files_removes_what_the_old_one_had_and_does_not_add_the_path_twice()
    {
        _machine.Release(Payload);
        _ = await RunAsync("setup", "install");
        await File.WriteAllTextAsync(Path.Combine(Layout.InstallDirectory, "old-only.dll"), "left by an earlier version", Ct);
        await File.WriteAllTextAsync(Path.Combine(_machine.PayloadDirectory, "ag1s-host.exe"), "host, newer", Ct);
        _machine.Release(new Dictionary<string, string>(Payload, StringComparer.Ordinal) { ["ag1s-host.exe"] = "host, newer" });

        (int exit, ScriptedTerminal terminal) = await RunAsync("setup", "install");

        Assert.Equal(0, exit);
        Assert.Equal("host, newer", await File.ReadAllTextAsync(Path.Combine(Layout.InstallDirectory, "ag1s-host.exe"), Ct));
        Assert.False(File.Exists(Path.Combine(Layout.InstallDirectory, "old-only.dll")));
        Assert.Single(_machine.UserPath!.Split(';'), entry => SetupRun.Same(entry, Layout.InstallDirectory));
        Assert.Contains("already on your PATH", terminal.Output, StringComparison.Ordinal);
    }

    [Fact]
    public async Task On_a_windows_build_before_22631_nothing_is_installed_and_the_exit_is_3()
    {
        _machine.Release(Payload);
        _machine.OsBuild = 22621;

        (int exit, ScriptedTerminal terminal) = await RunAsync("setup", "install");

        Assert.Equal(ExitCodes.UnsupportedSystem, exit);
        AssertNothingInstalled();
        Assert.Contains("build 22631", string.Concat(terminal.Errors), StringComparison.Ordinal);
    }

    [Fact]
    public void An_empty_manifest_cannot_describe_an_installable_release()
    {
        _machine.Release(new Dictionary<string, string>(StringComparer.Ordinal));
        Assert.NotEmpty(PayloadManifest.Verify(_machine.PayloadDirectory).Problems);
    }

    [Theory]
    [InlineData("changed")]
    [InlineData("extra")]
    [InlineData("missing")]
    [InlineData("no manifest")]
    [InlineData("bad manifest")]
    [InlineData("escaping path")]
    public async Task A_payload_that_does_not_match_its_manifest_installs_nothing(string tampering)
    {
        _machine.Release(Payload, manifest: tampering is not "no manifest");
        string release = _machine.PayloadDirectory;
        switch (tampering)
        {
            case "changed":
                await File.WriteAllTextAsync(Path.Combine(release, "ag1s-host.exe"), "host, tampered", Ct);
                break;
            case "extra":
                await File.WriteAllTextAsync(Path.Combine(release, "planted.dll"), "not in the manifest", Ct);
                break;
            case "missing":
                File.Delete(Path.Combine(release, "contained", "ag1s-toolhost.exe"));
                break;
            case "bad manifest":
                await File.WriteAllTextAsync(Path.Combine(release, SetupLayout.ManifestFile), "[1, 2]", Ct);
                break;
            case "escaping path":
                await File.WriteAllTextAsync(Path.Combine(release, SetupLayout.ManifestFile), "{\"../outside.exe\":\"" + new string('0', 64) + "\"}", Ct);
                break;
        }

        (int exit, ScriptedTerminal terminal) = await RunAsync("setup", "install");

        Assert.Equal(ExitCodes.Failure, exit);
        AssertNothingInstalled();
        Assert.Contains("nothing was installed", string.Concat(terminal.Errors), StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task The_installation_itself_is_not_installed_over_itself()
    {
        _machine.Release(Payload);
        _ = await RunAsync("setup", "install");
        _machine.PayloadDirectory = Layout.InstallDirectory;

        (int exit, _) = await RunAsync("setup", "install");

        Assert.Equal(ExitCodes.Usage, exit);
    }

    [Fact]
    public async Task A_shortcut_the_desktop_could_not_make_is_said_and_fails_the_install()
    {
        _machine.Release(Payload);
        _machine.ShortcutExitCode = 1;

        (int exit, ScriptedTerminal terminal) = await RunAsync("setup", "install");

        Assert.Equal(ExitCodes.Failure, exit);
        Assert.Contains("Start-menu shortcut (exit 1)", string.Concat(terminal.Errors), StringComparison.Ordinal);
        Assert.NotNull(_machine.Entry);
    }

    [Fact]
    public async Task Uninstall_removes_what_install_made_puts_the_path_back_as_it_was_and_keeps_the_data()
    {
        string before = _machine.UserPath!;
        _machine.Release(Payload);
        _ = await RunAsync("setup", "install");
        Directory.CreateDirectory(Layout.DataDirectory);
        var asked = new List<bool>();

        (int exit, ScriptedTerminal terminal) = await UninstallAsync(purge: false, asked, answer: true);

        Assert.Equal(0, exit);
        Assert.Equal([false], asked);
        Assert.False(Directory.Exists(Layout.InstallDirectory));
        Assert.False(File.Exists(Layout.ShortcutPath));
        Assert.Equal(before, _machine.UserPath);
        Assert.Null(_machine.Entry);
        Assert.Contains(_machine.Runs, run => run.Arguments is ["--setup-unregister"]);
        Assert.True(Directory.Exists(Layout.DataDirectory));
        Assert.Contains("Kept your data in " + Layout.DataDirectory, terminal.Output, StringComparison.Ordinal);
        Assert.Empty(_machine.DeletedWhenExited);
    }

    [Fact]
    public async Task Uninstall_from_the_installation_leaves_its_own_executable_to_be_deleted_once_it_has_ended()
    {
        _machine.Release(Payload);
        _ = await RunAsync("setup", "install");
        _machine.ProcessPath = Path.Combine(Layout.InstallDirectory, "ag1s.exe");

        (int exit, _) = await UninstallAsync(purge: false, [], answer: true);

        Assert.Equal(0, exit);
        Assert.Equal([(_machine.ProcessPath, Layout.InstallDirectory)], _machine.DeletedWhenExited);
        Assert.Equal(["ag1s.exe"], Directory.EnumerateFileSystemEntries(Layout.InstallDirectory).Select(Path.GetFileName), StringComparer.Ordinal);
    }

    [Fact]
    public async Task When_the_host_does_not_undo_its_share_nothing_is_uninstalled()
    {
        _machine.Release(Payload);
        _ = await RunAsync("setup", "install");
        string installed = _machine.UserPath!;

        (int exit, ScriptedTerminal terminal) = await UninstallAsync(purge: false, [], answer: false);

        Assert.Equal(ExitCodes.Failure, exit);
        Assert.True(File.Exists(Path.Combine(Layout.InstallDirectory, "ag1s-host.exe")));
        Assert.True(File.Exists(Layout.ShortcutPath));
        Assert.Equal(installed, _machine.UserPath);
        Assert.NotNull(_machine.Entry);
        Assert.Contains("nothing was uninstalled", string.Concat(terminal.Errors), StringComparison.Ordinal);
    }

    [Fact]
    public async Task With_purge_the_host_is_asked_for_its_keys_too_and_the_data_directory_is_deleted()
    {
        _machine.Release(Payload);
        _ = await RunAsync("setup", "install");
        Directory.CreateDirectory(Path.Combine(Layout.DataDirectory, "journal"));
        var asked = new List<bool>();

        (int exit, ScriptedTerminal terminal) = await UninstallAsync(purge: true, asked, answer: true);

        Assert.Equal(0, exit);
        Assert.Equal([true], asked);
        Assert.False(Directory.Exists(Layout.DataDirectory));
        Assert.Contains("Deleted your data in " + Layout.DataDirectory, terminal.Output, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Uninstall_retries_a_program_image_briefly_held_after_the_host_exits(bool nested)
    {
        _machine.Release(Payload);
        _ = await RunAsync("setup", "install");
        var files = new HeldImage(2, nested);

        (int exit, _) = await UninstallAsync(purge: false, [], answer: true, files);

        Assert.Equal(0, exit);
        Assert.Equal(2, files.Pauses);
        Assert.False(Directory.Exists(Layout.InstallDirectory));
        Assert.Null(_machine.Entry);
    }

    [Fact]
    public async Task Uninstall_reports_a_persistent_lock_and_preserves_the_uninstall_entry_for_retry()
    {
        _machine.Release(Payload);
        _ = await RunAsync("setup", "install");
        var files = new HeldImage(int.MaxValue);
        string? path = _machine.UserPath;

        _ = await Assert.ThrowsAsync<UnauthorizedAccessException>(() => UninstallAsync(purge: false, [], answer: true, files));

        Assert.Equal(SetupFiles.RetryPauses.Length, files.Pauses);
        Assert.True(File.Exists(Path.Combine(Layout.InstallDirectory, "ag1s-host.exe")));
        Assert.True(File.Exists(Path.Combine(Layout.InstallDirectory, "ag1s.exe")));
        Assert.True(File.Exists(Layout.ShortcutPath));
        Assert.Equal(path, _machine.UserPath);
        Assert.NotNull(_machine.Entry);
        Assert.Equal(0, (await UninstallAsync(purge: false, [], answer: true)).Exit);
    }

    [Fact]
    public async Task Uninstall_refuses_a_linked_installation_before_revoke_or_purge()
    {
        _machine.Release(Payload);
        _ = await RunAsync("setup", "install");
        Directory.CreateDirectory(Layout.DataDirectory);
        var asked = new List<bool>();

        (int exit, _) = await UninstallAsync(purge: true, asked, answer: true, new LinkedRoot());

        Assert.Equal(ExitCodes.Failure, exit);
        Assert.Empty(asked);
        Assert.True(Directory.Exists(Layout.DataDirectory));
        Assert.True(File.Exists(Path.Combine(Layout.InstallDirectory, "ag1s-host.exe")));
        Assert.NotNull(_machine.Entry);
    }

    private sealed class LinkedRoot : SetupFiles
    {
        public override bool IsReparsePoint(string path) => true;
    }

    private sealed class HeldImage(int refusals, bool nested = false) : SetupFiles
    {
        public int Pauses { get; private set; }

        public override void DeleteTree(string directory)
        {
            if (nested && string.Equals(Path.GetFileName(directory), "contained", StringComparison.OrdinalIgnoreCase) && Pauses < refusals)
            {
                throw new IOException("The test directory is still in use.", unchecked((int)0x80070020));
            }

            base.DeleteTree(directory);
        }

        public override void DeleteFile(string file)
        {
            if (!nested && string.Equals(Path.GetFileName(file), "ag1s-host.exe", StringComparison.OrdinalIgnoreCase) && Pauses < refusals)
            {
                throw new UnauthorizedAccessException("The test host image is still mapped.");
            }

            base.DeleteFile(file);
        }

        public override Task PauseAsync(TimeSpan span)
        {
            Assert.Equal(SetupFiles.RetryPauses[Pauses++], span);
            return Task.CompletedTask;
        }
    }

    private async Task<(int Exit, ScriptedTerminal Terminal)> UninstallAsync(bool purge, List<bool> asked, bool answer, SetupFiles? files = null)
    {
        var terminal = new ScriptedTerminal();
        int exit = await new SetupRun(_machine, terminal, "9.9.9", fileSystem: files).UninstallAsync(
            purge,
            (all, _) =>
            {
                asked.Add(all);
                return Task.FromResult(answer);
            },
            Ct);
        return (exit, terminal);
    }

    private void AssertNothingInstalled()
    {
        Assert.False(Directory.Exists(Layout.InstallDirectory));
        Assert.Equal(@"C:\Tools;%USERPROFILE%\bin", _machine.UserPath);
        Assert.Null(_machine.Entry);
        Assert.Empty(_machine.Runs);
    }

    private async Task<(int Exit, ScriptedTerminal Terminal)> RunAsync(params string[] arguments)
    {
        var terminal = new ScriptedTerminal();
        var connector = new PipeConnector("ag1s-test-absent-" + Environment.ProcessId, Path.Combine(_machine.LocalApplicationData, "absent", "ag1s-host.exe"));
        int exit = await CliApp.RunAsync(new CliContext(terminal, connector, Offline: false, "9.9.9", TimeProvider.System, _machine), arguments, Ct);
        return (exit, terminal);
    }
}
