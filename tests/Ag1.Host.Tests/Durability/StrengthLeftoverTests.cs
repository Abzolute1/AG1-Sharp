using System.Diagnostics;
using Ag1.Host.Tests.Support;

namespace Ag1.Host.Tests.Durability;

/// <summary>
/// Break-it pass, 2026-12-11: a strength check whose Host was killed leaves its copy of the project in the temporary folder of the
/// session's scratch directory, its <c>node_modules</c> a junction to the workspace's. The next Host removes such copies at its start, as
/// it rolls back what else a killed run left, before any tool host runs; the junction is removed as a link and the workspace is untouched.
/// </summary>
public sealed class StrengthLeftoverTests
{
    [Fact]
    public async Task The_copies_a_killed_strength_check_left_are_removed_when_the_Host_next_starts_and_nothing_else_is()
    {
        await using HostBench bench = await HostBench.StartAsync();
        string workspace = bench.NewDirectory();
        string dependency = Path.Combine(workspace, "node_modules", "tiny-dep");
        Directory.CreateDirectory(dependency);
        await File.WriteAllTextAsync(Path.Combine(dependency, "index.js"), "export {};\n", TestContext.Current.CancellationToken);
        string scratch = Path.Combine(bench.Options.DataDirectory, "sessions", "s1", "scratch-t2");
        string inContainer = Path.Combine(scratch, "profile", "AppData", "Local", "Packages", "p", "AC", "Temp", "ag1s-s0123abcd");
        string inTmp = Path.Combine(scratch, "tmp", "ag1s-s89ef4567");
        string other = Path.Combine(scratch, "tmp", "ag1s-something-else");

        await bench.RestartAsync(whileStopped: () =>
        {
            foreach (string folder in new[] { inContainer, inTmp, other })
            {
                Directory.CreateDirectory(folder);
                File.WriteAllText(Path.Combine(folder, "package.json"), "{}");
            }

            Junction(Path.Combine(inContainer, "node_modules"), Path.Combine(workspace, "node_modules"));
        });

        Assert.False(Directory.Exists(inContainer));
        Assert.False(Directory.Exists(inTmp));
        Assert.True(File.Exists(Path.Combine(other, "package.json")));
        Assert.Equal("export {};\n", await File.ReadAllTextAsync(Path.Combine(dependency, "index.js"), TestContext.Current.CancellationToken));
    }

    private static void Junction(string link, string target)
    {
        var start = new ProcessStartInfo("cmd.exe", ["/d", "/c", "mklink", "/J", link, target]) { CreateNoWindow = true, UseShellExecute = false, RedirectStandardOutput = true, RedirectStandardError = true };
        using Process made = Process.Start(start)!;
        made.WaitForExit();
        Assert.Equal(0, made.ExitCode);
    }
}
