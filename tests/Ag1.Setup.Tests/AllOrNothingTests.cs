using System.Diagnostics;
using Ag1.Cli.Setup;
using Ag1.Cli.Tests.Support;
using Ag1.Setup.Tests.Support;

namespace Ag1.Setup.Tests;

/// <summary>
/// <c>ag1s setup install</c>'s own code, as the window and the command run it, on the setup tests' fake machine and a real temporary
/// folder: an update with a failure injected at every point it can fail ends in exactly one of two states, the earlier version whole by
/// its manifest or the new one whole by its; what an interrupted run left is put right by the next; and no folder setup works in may be
/// a link.
/// </summary>
public sealed class AllOrNothingTests : IDisposable
{
    private static readonly string[] Names =
    [
        "ag1s.exe", "ag1s-host.exe", "ag1s-desktop.exe", "contained/ag1s-toolhost.exe", "contained/ag1s-probe.exe", "Assets/AppIcon.ico", "lib/a.dll", "lib/b.dll",
    ];

    private readonly FakeSetupMachine _machine = new();

    private SetupLayout Layout => SetupLayout.For(_machine);

    public void Dispose() => _machine.Dispose();

    /// <summary>Every point of an update that can fail: each file's copy, the check of the staged copy, the access entry, each rename, the cleanup.</summary>
    public static TheoryData<string> Points()
    {
        var points = new TheoryData<string>();
        for (int file = 1; file <= Names.Length + 1; file++)
        {
            points.Add("copy:" + file);
        }

        points.Add("verify");
        points.Add("replaced-manifest");
        points.Add("contained");
        points.Add("move:1");
        points.Add("move:2");
        points.Add("move:2+restore");
        points.Add("cleanup");
        return points;
    }

    [Theory]
    [MemberData(nameof(Points))]
    public async Task An_update_that_fails_at_any_point_leaves_one_version_whole(string point)
    {
        await InstallAsync("1", new SetupFiles());
        var faults = new Faults(point);
        var machine = new StepMachine(_machine) { Refuse = Is(point, "contained") ? SetupStep.AllowContained : null };
        Release("2");

        int exit;
        try
        {
            exit = await new SetupRun(machine, new KeptOutput(), "0.2.0", fileSystem: faults).InstallAsync(TestContext.Current.CancellationToken);
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            exit = -1;
        }

        Assert.True(faults.Struck || Is(point, "contained"), $"The fault at {point} was never reached.");
        string? whole = WholeVersion();
        switch (point)
        {
            case "cleanup":
                // The swap was made; only deleting the earlier version failed, which the next setup does.
                Assert.Equal(0, exit);
                Assert.Equal("2", whole);
                Assert.True(Directory.Exists(Layout.OldDirectory));
                break;
            case "move:2+restore":
                // Both the swap and its undoing were refused: the earlier version is whole aside, and the next run puts it back.
                Assert.Equal(-1, exit);
                Assert.Null(whole);
                Assert.Empty(PayloadManifest.Verify(Layout.OldDirectory).Problems);
                Assert.Equal(0, await InstallAsync("2", new SetupFiles()));
                Assert.Equal("2", WholeVersion());
                break;
            default:
                Assert.NotEqual(0, exit);
                Assert.Equal("1", whole);
                Assert.False(Directory.Exists(Layout.OldDirectory));
                break;
        }

        Assert.False(Directory.Exists(Layout.StagingDirectory), "The staging folder is left.");
    }

    [Theory]
    [InlineData(1, 1)]
    [InlineData(1, 2)]
    [InlineData(1, 99)]
    [InlineData(2, 1)]
    [InlineData(2, 2)]
    [InlineData(2, 99)]
    public async Task A_rename_refused_for_a_moment_is_tried_again_and_refused_for_long_ends_as_a_failed_rename(int rename, int refusals)
    {
        await InstallAsync("1", new SetupFiles());
        Release("2");
        var held = new HeldFor(rename, refusals);
        var output = new KeptOutput();

        int exit;
        try
        {
            exit = await new SetupRun(_machine, output, "0.2.0", fileSystem: held).InstallAsync(TestContext.Current.CancellationToken);
        }
        catch (IOException)
        {
            exit = -1;
        }

        if (refusals <= 2)
        {
            // A handle a scanner or the indexer let go of: installed, and nothing said about it.
            Assert.Equal(0, exit);
            Assert.Equal("2", WholeVersion());
            Assert.Equal(refusals, held.Pauses);
            Assert.DoesNotContain("used by another process", output.Errors + output.Output, StringComparison.Ordinal);
        }
        else
        {
            // Held past every try (five, about two seconds): exactly a failed rename.
            Assert.Equal(-1, exit);
            Assert.Equal(SetupFiles.RetryPauses.Length, held.Pauses);
            Assert.Equal("1", WholeVersion());
            Assert.False(Directory.Exists(Layout.OldDirectory));
        }

        Assert.False(Directory.Exists(Layout.StagingDirectory));
    }

    [Fact]
    public void Only_access_denied_and_sharing_or_lock_violations_are_tried_again()
    {
        Assert.True(SetupFiles.IsPassing(new UnauthorizedAccessException()));
        Assert.True(SetupFiles.IsPassing(new IOException("sharing", unchecked((int)0x80070020))));
        Assert.True(SetupFiles.IsPassing(new IOException("lock", unchecked((int)0x80070021))));
        Assert.True(SetupFiles.IsPassing(new IOException("denied", unchecked((int)0x80070005))));
        Assert.False(SetupFiles.IsPassing(new IOException("exists", unchecked((int)0x800700B7))));
        Assert.False(SetupFiles.IsPassing(new IOException("not found", unchecked((int)0x80070003))));
        Assert.False(SetupFiles.IsPassing(new IOException("plain")));
        Assert.False(SetupFiles.IsPassing(new InvalidOperationException()));
    }

    [Fact]
    public async Task A_file_held_open_in_the_installation_leaves_the_earlier_version_untouched()
    {
        await InstallAsync("1", new SetupFiles());
        Release("2");
        int exit;
        using (new FileStream(Path.Combine(Layout.InstallDirectory, "ag1s-host.exe"), FileMode.Open, FileAccess.Read, FileShare.Read))
        {
            try
            {
                exit = await new SetupRun(_machine, new KeptOutput(), "0.2.0").InstallAsync(TestContext.Current.CancellationToken);
            }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException)
            {
                exit = -1;
            }
        }

        Assert.NotEqual(0, exit);
        Assert.Equal("1", WholeVersion());
        Assert.False(Directory.Exists(Layout.StagingDirectory));
        Assert.False(Directory.Exists(Layout.OldDirectory));
    }

    [Fact]
    public async Task A_program_running_from_the_installation_stops_the_install_before_anything_changes()
    {
        await InstallAsync("1", new SetupFiles());
        Release("2");
        _machine.Running.Add("ag1s-host.exe (process 4242)");
        var output = new KeptOutput();

        int exit = await new SetupRun(_machine, output, "0.2.0").InstallAsync(TestContext.Current.CancellationToken);

        Assert.Equal(1, exit);
        Assert.Contains("ag1s-host.exe (process 4242)", output.Errors, StringComparison.Ordinal);
        Assert.Equal("1", WholeVersion());
        Assert.False(Directory.Exists(Layout.StagingDirectory));
    }

    [Fact]
    public async Task An_installation_moved_aside_by_an_interrupted_run_is_put_back_first()
    {
        await InstallAsync("1", new SetupFiles());
        Directory.Move(Layout.InstallDirectory, Layout.OldDirectory);
        Directory.CreateDirectory(Path.Combine(Layout.StagingDirectory, "half"));
        await File.WriteAllTextAsync(Path.Combine(Layout.StagingDirectory, "half", "copied.dll"), "half a copy", TestContext.Current.CancellationToken);
        Release("2");
        var output = new KeptOutput();
        var faults = new Faults("verify");

        // The interrupted run's folders are put right before this run fails at its own check: the earlier version is back.
        try
        {
            _ = await new SetupRun(_machine, output, "0.2.0", fileSystem: faults).InstallAsync(TestContext.Current.CancellationToken);
        }
        catch (IOException)
        {
            // The injected failure.
        }

        Assert.Contains("Put back the earlier installation", output.Output, StringComparison.Ordinal);
        Assert.Equal("1", WholeVersion());
        Assert.False(Directory.Exists(Layout.OldDirectory));
        Assert.False(Directory.Exists(Layout.StagingDirectory));
    }

    [Fact]
    public async Task An_earlier_version_left_beside_a_whole_installation_is_deleted_by_the_next_run()
    {
        await InstallAsync("1", new SetupFiles());
        Directory.CreateDirectory(Layout.OldDirectory);
        await File.WriteAllTextAsync(Path.Combine(Layout.OldDirectory, "ag1s.exe"), "an earlier version", TestContext.Current.CancellationToken);
        Release("2");

        Assert.Equal(0, await new SetupRun(_machine, new KeptOutput(), "0.2.0").InstallAsync(TestContext.Current.CancellationToken));

        Assert.Equal("2", WholeVersion());
        Assert.False(Directory.Exists(Layout.OldDirectory));
    }

    [Theory]
    [InlineData("install")]
    [InlineData("staging")]
    [InlineData("old")]
    public async Task A_folder_setup_works_in_that_is_a_junction_is_refused_and_never_entered(string which)
    {
        Release("1");
        string target = Directory.CreateDirectory(Path.Combine(_machine.LocalApplicationData, "elsewhere")).FullName;
        await File.WriteAllTextAsync(Path.Combine(target, "keep.txt"), "not setup's", TestContext.Current.CancellationToken);
        string link = which switch
        {
            "install" => Layout.InstallDirectory,
            "staging" => Layout.StagingDirectory,
            _ => Layout.OldDirectory,
        };
        Directory.CreateDirectory(Path.GetDirectoryName(link)!);
        Junction(link, target);
        var output = new KeptOutput();

        int exit = await new SetupRun(_machine, output, "0.1.0").InstallAsync(TestContext.Current.CancellationToken);

        Assert.Equal(1, exit);
        Assert.Contains("is a link to another place", output.Errors, StringComparison.Ordinal);
        Assert.Equal("keep.txt", Path.GetFileName(Assert.Single(Directory.EnumerateFileSystemEntries(target))));
        Assert.True(File.GetAttributes(link).HasFlag(FileAttributes.ReparsePoint));
        Directory.Delete(link);
    }

    private async Task<int> InstallAsync(string version, SetupFiles files)
    {
        Release(version);
        return await new SetupRun(_machine, new KeptOutput(), "0." + version + ".0", fileSystem: files).InstallAsync(TestContext.Current.CancellationToken);
    }

    /// <summary>Writes release <paramref name="version"/>: each file's content names it.</summary>
    private void Release(string version) =>
        _machine.Release(Names.ToDictionary(static name => name, name => name + " of version " + version, StringComparer.Ordinal));

    /// <summary>The version whole in the installation's folder by its manifest, or null when it is missing or not whole.</summary>
    private string? WholeVersion()
    {
        string install = Layout.InstallDirectory;
        if (!Directory.Exists(install) || PayloadManifest.Verify(install).Problems.Count > 0)
        {
            return null;
        }

        string client = File.ReadAllText(Path.Combine(install, "ag1s.exe"));
        string version = client[^1..];
        return Names.All(name => Is(File.ReadAllText(Path.Combine(install, name)), name + " of version " + version)) ? version : null;
    }

    private static bool Is(string one, string other) => string.Equals(one, other, StringComparison.Ordinal);

    private static void Junction(string link, string target)
    {
        using var process = Process.Start(new ProcessStartInfo(Path.Combine(Environment.SystemDirectory, "cmd.exe"), ["/d", "/c", "mklink", "/J", link, target]) { UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true })!;
        process.WaitForExit();
        Assert.Equal(0, process.ExitCode);
    }

    /// <summary>
    /// The real file system, its <paramref name="rename"/>th swap rename refused <paramref name="refusals"/> times with a sharing
    /// violation, as a handle a virus scanner holds for a moment refuses it; its pauses counted, not waited.
    /// </summary>
    private sealed class HeldFor(int rename, int refusals) : SetupFiles
    {
        private int _refused;

        public int Pauses { get; private set; }

        public override void Move(string from, string to)
        {
            // The first rename moves the installation aside; the second moves the staged copy in. Putting the earlier one back is never refused.
            bool chosen = rename == 1
                ? to.EndsWith(".setup-old.ag1s", StringComparison.Ordinal)
                : from.EndsWith(".setup-staging.ag1s", StringComparison.Ordinal);
            if (chosen && _refused < refusals)
            {
                _refused++;
                throw new IOException("The process cannot access the file because it is being used by another process.", unchecked((int)0x80070020));
            }

            base.Move(from, to);
        }

        public override Task PauseAsync(TimeSpan span)
        {
            Pauses++;
            return Task.CompletedTask;
        }
    }

    /// <summary>The real file system, failing once at one point as Windows would (a file in use, access denied).</summary>
    private sealed class Faults(string point) : SetupFiles
    {
        private int _copies;
        private int _moves;

        public bool Struck { get; private set; }

        public override void Copy(string from, string to)
        {
            if (Is(point, "copy:" + ++_copies))
            {
                Strike();
            }

            base.Copy(from, to);
            if (Is(point, "replaced-manifest") && string.Equals(Path.GetFileName(to), SetupLayout.ManifestFile, StringComparison.Ordinal))
            {
                // The staged release still passes its own hashes. It must match the manifest first verified.
                string program = Path.Combine(Path.GetDirectoryName(to)!, "ag1s.exe");
                string before = PayloadManifest.Hash(program);
                File.AppendAllText(program, " substituted");
                string revised = File.ReadAllText(to).Replace(before, PayloadManifest.Hash(program), StringComparison.Ordinal);
                File.WriteAllText(to, revised);
                Assert.Empty(PayloadManifest.Verify(Path.GetDirectoryName(to)!).Problems);
                Struck = true;
            }

            if (Is(point, "verify") && _copies == 2)
            {
                // A copy that did not come out as its source: the check of the staged copy must find it.
                Struck = true;
                File.AppendAllText(to, " damaged");
            }
        }

        public override void Move(string from, string to)
        {
            _moves++;
            if (Is(point, "move:" + _moves) || (Is(point, "move:2+restore") && _moves >= 2))
            {
                Strike();
            }

            base.Move(from, to);
        }

        public override void DeleteTree(string directory)
        {
            if (Is(point, "cleanup") && directory.EndsWith(".setup-old.ag1s", StringComparison.Ordinal))
            {
                Strike();
            }

            base.DeleteTree(directory);
        }

        private void Strike()
        {
            Struck = true;
            throw new IOException("The process cannot access the file because it is being used by another process.");
        }
    }
}
