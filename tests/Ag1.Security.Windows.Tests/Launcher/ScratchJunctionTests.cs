using System.Diagnostics;
using Ag1.Domain.Ids;
using Ag1.Security.Windows.Launching;

namespace Ag1.Security.Windows.Tests.Launcher;

/// <summary>
/// Break-it pass, 2026-12-11: a strength check whose Host is killed leaves its copy of the project in the container's temporary folder, inside
/// the session's scratch directory, never in the workspace; and that copy's <c>node_modules</c> is a directory junction to the workspace's.
/// Removing the scratch directories when the workspace is forgotten removes the junction as a link and never enters what it points to.
/// </summary>
public sealed class ScratchJunctionTests
{
    [Fact]
    public async Task A_junction_a_killed_strength_check_left_in_the_scratch_directory_is_removed_without_reaching_the_workspace()
    {
        DirectoryInfo root = Directory.CreateTempSubdirectory("ag1s-scratch-junction-");
        try
        {
            string workspace = Path.Combine(root.FullName, "workspace");
            string dependency = Path.Combine(workspace, "node_modules", "tiny-dep");
            Directory.CreateDirectory(dependency);
            await File.WriteAllTextAsync(Path.Combine(dependency, "index.js"), "export {};\n", TestContext.Current.CancellationToken);

            var id = new WorkspaceId(42);
            string data = Path.Combine(root.FullName, "data");
            string session = Path.Combine(data, "sessions", "s1");
            string copy = Path.Combine(session, "scratch-t2", "profile", "AppData", "Local", "Packages", "p", "AC", "Temp", "ag1s-s01234567");
            Directory.CreateDirectory(copy);
            await File.WriteAllTextAsync(Path.Combine(session, "workspace"), id.ToString(), TestContext.Current.CancellationToken);
            await File.WriteAllTextAsync(Path.Combine(copy, "package.json"), "{}", TestContext.Current.CancellationToken);
            Junction(Path.Combine(copy, "node_modules"), Path.Combine(workspace, "node_modules"));
            Assert.True(File.Exists(Path.Combine(copy, "node_modules", "tiny-dep", "index.js")));

            Assert.Equal(1, await SessionScratch.DeleteForWorkspaceAsync(data, id, TimeProvider.System, TestContext.Current.CancellationToken));

            Assert.False(Directory.Exists(session));
            Assert.Equal("export {};\n", await File.ReadAllTextAsync(Path.Combine(dependency, "index.js"), TestContext.Current.CancellationToken));
        }
        finally
        {
            root.Delete(recursive: true);
        }
    }

    private static void Junction(string link, string target)
    {
        var start = new ProcessStartInfo("cmd.exe", ["/d", "/c", "mklink", "/J", link, target]) { CreateNoWindow = true, UseShellExecute = false, RedirectStandardOutput = true, RedirectStandardError = true };
        using Process made = Process.Start(start)!;
        made.WaitForExit();
        Assert.Equal(0, made.ExitCode);
    }
}
