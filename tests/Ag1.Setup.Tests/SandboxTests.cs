using System.Security.Cryptography;
using Ag1.Cli.Setup;

namespace Ag1.Setup.Tests;

/// <summary>
/// The sandbox the window's pictures are taken in: an install through it writes only inside its folder, its <c>copy</c> failure removes
/// what a first copy made, and a sandbox is only ever a fully qualified folder.
/// </summary>
public sealed class SandboxTests : IDisposable
{
    private readonly string _root = Directory.CreateTempSubdirectory("ag1s-setup-sandbox-").FullName;

    public void Dispose() => Directory.Delete(_root, recursive: true);

    [Fact]
    public async Task An_install_in_a_sandbox_writes_only_inside_its_folder()
    {
        var sandbox = new SetupSandbox(_root);
        Release(sandbox);
        SandboxSetupMachine machine = sandbox.Machine();
        var model = new SetupWindowModel(machine, SetupFacts.Read(machine, "0.1.0", static _ => null), static update => update(), sandbox.Pace);

        await model.InstallAsync();

        Assert.Equal(SetupPage.Done, model.Page);
        Assert.True(machine.Isolated);
        Assert.StartsWith(_root, SetupLayout.For(machine).InstallDirectory, StringComparison.OrdinalIgnoreCase);
        Assert.StartsWith(_root, SetupLayout.For(machine).ShortcutPath, StringComparison.OrdinalIgnoreCase);
        Assert.True(File.Exists(SetupLayout.For(machine).ShortcutPath));
        Assert.EndsWith(SetupLayout.For(machine).InstallDirectory, await File.ReadAllTextAsync(Path.Combine(_root, "registry", "path.txt"), TestContext.Current.CancellationToken), StringComparison.Ordinal);
        Assert.Contains("NoRepair=1", await File.ReadAllTextAsync(Path.Combine(_root, "registry", "uninstall.txt"), TestContext.Current.CancellationToken), StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_sandboxed_copy_failure_fails_the_copy_and_leaves_nothing()
    {
        var sandbox = new SetupSandbox(_root) { Fail = "copy" };
        Release(sandbox);
        SandboxSetupMachine machine = sandbox.Machine();
        var model = new SetupWindowModel(machine, SetupFacts.Read(machine, "0.1.0", static _ => null), static update => update(), sandbox.Pace);

        await model.InstallAsync();

        Assert.Equal(SetupStep.CopyFiles, model.FailedStep);
        Assert.Equal("The process cannot access the file 'ag1s-host.exe' because it is being used by another process.", model.Reason);
        Assert.False(Directory.Exists(SetupLayout.For(machine).InstallDirectory));
        Assert.False(Directory.Exists(Path.Combine(_root, "registry")));
    }

    [Fact]
    public void A_sandbox_whose_Windows_is_older_is_blocked_on_the_welcome()
    {
        var sandbox = new SetupSandbox(_root) { Fail = "windows" };
        Release(sandbox);

        Assert.StartsWith("AG1 Sharp needs Windows 11 version 23H2", SetupFacts.Read(sandbox.Machine(), "0.1.0", static _ => null).Blocker, StringComparison.Ordinal);
    }

    [Fact]
    public void Only_a_full_path_after_the_sandbox_argument_makes_a_sandbox_and_never_the_environment()
    {
        Assert.Null(SetupSandbox.FromArguments(["ag1s-setup.exe"]));
        Assert.Null(SetupSandbox.FromArguments(["ag1s-setup.exe", "--sandbox", @"relative\folder"]));
        Assert.Null(SetupSandbox.FromArguments(["ag1s-setup.exe", "--sandbox"]));
        Assert.Null(SetupSandbox.FromArguments(["--sandbox", _root]));

        SetupSandbox? sandbox = SetupSandbox.FromArguments(["ag1s-setup.exe", "--sandbox", _root, "--sandbox-theme", "light", "--sandbox-scale", "1.5", "--sandbox-fail", "copy"]);

        Assert.NotNull(sandbox);
        Assert.Equal(_root, sandbox.Root);
        Assert.Equal("light", sandbox.Theme);
        Assert.Equal(1.5, sandbox.Scale);
        Assert.Equal("copy", sandbox.Fail);
    }

    [Fact]
    public void The_setup_program_reads_no_environment_variable_that_could_make_it_a_sandbox()
    {
        // The variable of the first version: a person's environment can never switch a double-clicked setup into a sandbox.
        string[] sources = Directory.GetFiles(Path.Combine(Root(), "src", "Ag1.Setup"), "*.cs", SearchOption.AllDirectories);
        Assert.All(sources, static source => Assert.DoesNotContain("AG1S_SETUP_SANDBOX", File.ReadAllText(source), StringComparison.Ordinal));
        Assert.All(sources, static source => Assert.DoesNotContain("GetEnvironmentVariable", File.ReadAllText(source), StringComparison.Ordinal));
    }

    private static string Root()
    {
        for (string? at = AppContext.BaseDirectory; at is not null; at = Path.GetDirectoryName(at))
        {
            if (File.Exists(Path.Combine(at, "Ag1.slnx")))
            {
                return at;
            }
        }

        throw new InvalidOperationException("Ag1.slnx not found");
    }

    private static void Release(SetupSandbox sandbox)
    {
        var files = new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["ag1s.exe"] = "client",
            ["ag1s-host.exe"] = "host",
            ["ag1s-desktop.exe"] = "desktop",
            ["contained/ag1s-toolhost.exe"] = "toolhost",
            ["Assets/AppIcon.ico"] = "icon",
        };
        var entries = new List<string>();
        foreach ((string relative, string content) in files)
        {
            string path = Path.Combine(sandbox.Release, relative);
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            File.WriteAllText(path, content);
            entries.Add("\"" + relative + "\":\"" + Convert.ToHexStringLower(SHA256.HashData(File.ReadAllBytes(path))) + "\"");
        }

        File.WriteAllText(Path.Combine(sandbox.Release, SetupLayout.ManifestFile), "{" + string.Join(",", entries) + "}");
    }
}
