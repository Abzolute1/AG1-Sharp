using System.Diagnostics;
using System.IO.Pipes;
using System.Text;
using Ag1.Domain.Errors;
using Ag1.Security.Windows.Launching;
using Ag1.Security.Windows.Tests.Support;
using Ag1.Testing.Manifest;

namespace Ag1.Security.Windows.Tests.Launcher;

/// <summary>
/// Design spec P3.4 contract 8: a contained process starts a command as its child. The child gets an empty
/// input and one pipe for everything it writes, and inherits no other handle of its parent.
/// </summary>
[Collection(InheritableHandles.Name)]
public sealed class ChildCommandTests
{
    private static readonly string Cmd = Path.Combine(Environment.SystemDirectory, "cmd.exe");
    private static readonly string PowerShell = Path.Combine(Environment.SystemDirectory, "WindowsPowerShell", "v1.0", "powershell.exe");

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task A_command_writes_both_its_streams_to_one_pipe_and_leaves_its_exit_code()
    {
        using ChildCommand command = ChildCommand.Start(Cmd, "\"" + Cmd + "\" /d /s /c \"echo to-out& echo to-err 1>&2& exit /b 7\"", Path.GetTempPath());

        string output = await ReadAllAsync(command);
        await command.WaitForExitAsync().WaitAsync(TimeSpan.FromSeconds(30), Ct);

        Assert.Equal(7, command.ExitCode());
        Assert.Contains("to-out", output, StringComparison.Ordinal);
        Assert.Contains("to-err", output, StringComparison.Ordinal);
        Assert.True(command.ProcessId > 0);
    }

    [Fact]
    public async Task A_command_is_given_exactly_the_allowlisted_variables_on_top_of_what_it_inherits()
    {
        // Plan revision 49, E3: what git is given; any other name is refused before anything starts.
        var variables = new Dictionary<string, string>(StringComparer.Ordinal) { ["GIT_CONFIG_NOSYSTEM"] = "1", ["GIT_CONFIG_GLOBAL"] = "NUL", ["GIT_TERMINAL_PROMPT"] = "0" };
        using ChildCommand command = ChildCommand.Start(Cmd, "\"" + Cmd + "\" /d /s /c \"set GIT_& set SystemRoot\"", Path.GetTempPath(), variables);

        string output = await ReadAllAsync(command);
        await command.WaitForExitAsync().WaitAsync(TimeSpan.FromSeconds(30), Ct);

        Assert.Contains("GIT_CONFIG_NOSYSTEM=1", output, StringComparison.Ordinal);
        Assert.Contains("GIT_CONFIG_GLOBAL=NUL", output, StringComparison.Ordinal);
        Assert.Contains("GIT_TERMINAL_PROMPT=0", output, StringComparison.Ordinal);
        Assert.Contains("SystemRoot=", output, StringComparison.OrdinalIgnoreCase);
        Assert.Throws<ArgumentException>(() => ChildCommand.Start(Cmd, "\"" + Cmd + "\" /d /c exit", Path.GetTempPath(), new Dictionary<string, string>(StringComparer.Ordinal) { ["PATH"] = "C:\\evil" }));
    }

    [Fact]
    public async Task A_command_starts_in_the_directory_it_is_given_and_reads_an_empty_input()
    {
        string directory = TestManifest.CreateFolder("ag1s-child-");
        try
        {
            using ChildCommand command = ChildCommand.Start(Cmd, "\"" + Cmd + "\" /d /s /c \"cd& findstr x& echo [input ended]\"", directory);

            string output = await ReadAllAsync(command);

            await command.WaitForExitAsync().WaitAsync(TimeSpan.FromSeconds(30), Ct);
            Assert.True(output.Contains(directory, StringComparison.OrdinalIgnoreCase), $"expected '{directory}' in: {output}");
            Assert.Contains("[input ended]", output, StringComparison.Ordinal);
        }
        finally
        {
            TestManifest.DeleteFolder(directory);
        }
    }

    [Fact]
    public async Task A_requested_input_file_must_be_read_and_cannot_silently_become_empty()
    {
        string directory = TestManifest.CreateFolder("ag1s-child-");
        try
        {
            string file = Path.Combine(directory, "stdin.txt");
            await File.WriteAllTextAsync(file, "payload\r\n", Ct);
            string line = "\"" + Cmd + "\" /d /s /c \"findstr payload\"";
            using (ChildCommand command = ChildCommand.Start(Cmd, line, directory, variables: null, file))
            {
                Assert.Equal("payload", (await ReadAllAsync(command)).Trim());
                await command.WaitForExitAsync().WaitAsync(TimeSpan.FromSeconds(30), Ct);
            }

            Assert.Throws<UnauthorizedAccessException>(() => ChildCommand.Start(Cmd, line, directory, variables: null, directory));
            Assert.Throws<FileNotFoundException>(() => ChildCommand.Start(Cmd, line, directory, variables: null, Path.Combine(directory, "absent")));
        }
        finally
        {
            TestManifest.DeleteFolder(directory);
        }
    }

    [Fact]
    public async Task The_standard_handles_of_a_command_are_an_empty_input_and_one_pipe()
    {
        using ChildCommand command = ChildCommand.Start(ProbeToolchain.ProbePath, "\"" + ProbeToolchain.ProbePath + "\" handles", Path.GetTempPath());

        string[] lines = (await ReadAllAsync(command)).Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);

        Assert.Equal(["STANDARD in FILE_TYPE_CHAR", "STANDARD out FILE_TYPE_PIPE", "STANDARD err FILE_TYPE_PIPE"], lines);
    }

    [Fact]
    public async Task Inheritable_handles_of_the_parent_do_not_reach_a_command()
    {
        using var parentReads = new AnonymousPipeServerStream(PipeDirection.In, HandleInheritability.Inheritable);
        using var parentWrites = new AnonymousPipeServerStream(PipeDirection.Out, HandleInheritability.Inheritable);
        using ChildCommand command = ChildCommand.Start(ProbeToolchain.ProbePath, "\"" + ProbeToolchain.ProbePath + "\" hang", Path.GetTempPath());
        using var output = new StreamReader(command.Output, Encoding.UTF8, detectEncodingFromByteOrderMarks: false, bufferSize: 256, leaveOpen: true);
        Assert.StartsWith("PID ", await output.ReadLineAsync(Ct), StringComparison.Ordinal);
        parentReads.DisposeLocalCopyOfClientHandle();
        parentWrites.DisposeLocalCopyOfClientHandle();

        // The child is alive and holds whatever it inherited. Neither pipe has a second end any more. It is ended
        // whatever the assertions find, so that a failing run leaves no process behind.
        int read;
        IOException broken;
        try
        {
            read = await parentReads.ReadAsync(new byte[1], Ct);
            broken = Assert.Throws<IOException>(() => parentWrites.WriteByte(1));
        }
        finally
        {
            command.Terminate();
            await command.WaitForExitAsync().WaitAsync(TimeSpan.FromSeconds(30), Ct);
        }

        Assert.Equal(0, read);
        Assert.NotNull(broken);
        Assert.Equal(unchecked((int)0xA61DEAD), command.ExitCode());
    }

    [Fact]
    public void A_command_that_cannot_be_started_is_a_containment_failure_in_both_kinds_of_job()
    {
        string missing = Path.Combine(Path.GetTempPath(), "ag1s-no-such-program.exe");

        ContainmentException notFound = Assert.Throws<ContainmentException>(() => ChildCommand.Start(missing, "\"" + missing + "\"", Path.GetTempPath()));
        ContainmentException noDirectory = Assert.Throws<ContainmentException>(() => ChildCommand.Start(Cmd, "\"" + Cmd + "\" /c exit", Path.Combine(Path.GetTempPath(), "ag1s-no-such-directory")));

        ContainmentException missingInJob = Assert.Throws<ContainmentException>(() => ChildCommand.StartInOwnJob(missing, "\"" + missing + "\"", Path.GetTempPath()));

        Assert.Equal(ErrorCodes.ContainmentSetupFailed, missingInJob.Code);
        Assert.Equal(ErrorCodes.ContainmentSetupFailed, notFound.Code);
        Assert.Equal(ErrorCodes.ContainmentSetupFailed, noDirectory.Code);
    }

    [Fact]
    public async Task Terminating_a_foreground_command_ends_its_nested_child_tree_even_without_an_outer_job()
    {
        string directory = TestManifest.CreateFolder("ag1s-child-tree-");
        string tick = Path.Combine(directory, "tick.txt");
        string pid = Path.Combine(directory, "child.pid");
        Process? nested = null;
        try
        {
            // 2026-12-11: plain text throughout, no encoded command line (Defender flagged one like it on 2026-12-10). The child reads
            // its script from a file on its standard input, and the parent's has no double quote to escape on its command line.
            string script = Path.Combine(directory, "child.txt");
            await File.WriteAllTextAsync(script, "Set-Content -LiteralPath '" + Ps(pid) + "' -Value $PID; while ($true) { Add-Content -LiteralPath '" + Ps(tick) + "' -Value x; Start-Sleep -Milliseconds 50 }\n", Ct);
            string parent = ""
                + "$child = Start-Process -FilePath '" + Ps(PowerShell) + "' -ArgumentList '-NoProfile','-Command','-' -RedirectStandardInput '" + Ps(script) + "' -NoNewWindow -PassThru; "
                + "Set-Content -LiteralPath '" + Ps(pid) + "' -Value $child.Id; "
                + "while ($true) { Start-Sleep -Seconds 1 }";
            Assert.DoesNotContain('"', parent);

            using (ChildCommand command = ChildCommand.Start(PowerShell, "\"" + PowerShell + "\" -NoProfile -Command \"" + parent + "\"", directory))
            {
                Assert.True(await AppearsAsync(pid, TimeSpan.FromSeconds(5)), "The nested child did not start.");
                nested = Process.GetProcessById(int.Parse((await File.ReadAllTextAsync(pid, Ct)).Trim(), System.Globalization.CultureInfo.InvariantCulture));
                Assert.True(await AppearsAsync(tick, TimeSpan.FromSeconds(5)), "The nested child did not begin its workload.");

                command.Terminate();
                await command.WaitForExitAsync().WaitAsync(TimeSpan.FromSeconds(10), Ct);
                Assert.True(await ExitsWithinAsync(nested, TimeSpan.FromSeconds(5)), "The foreground call left its nested child alive after termination.");
            }
        }
        finally
        {
            if (nested is not null)
            {
                try
                {
                    if (!nested.HasExited)
                    {
                        nested.Kill(entireProcessTree: true);
                        await nested.WaitForExitAsync(Ct).WaitAsync(TimeSpan.FromSeconds(5), Ct);
                    }
                }
                finally
                {
                    nested.Dispose();
                }
            }

            // Windows releases the inherited current-directory handle just after process exit is observed: tried again until it has.
            await DeleteWhenReleasedAsync(directory, TimeSpan.FromSeconds(10));
        }
    }

    private static async Task DeleteWhenReleasedAsync(string directory, TimeSpan timeout)
    {
        DateTimeOffset deadline = TimeProvider.System.GetUtcNow() + timeout;
        using var tick = new PeriodicTimer(TimeSpan.FromMilliseconds(50));
        while (true)
        {
            try
            {
                TestManifest.DeleteFolder(directory);
                return;
            }
            catch (IOException) when (TimeProvider.System.GetUtcNow() < deadline)
            {
                await tick.WaitForNextTickAsync(Ct);
            }
        }
    }

    private static string Ps(string path) => path.Replace("'", "''", StringComparison.Ordinal);

    private static async Task<bool> ExitsWithinAsync(Process process, TimeSpan timeout)
    {
        try
        {
            await process.WaitForExitAsync(Ct).WaitAsync(timeout, Ct);
            return true;
        }
        catch (TimeoutException)
        {
            return false;
        }
    }

    private static async Task<bool> AppearsAsync(string path, TimeSpan timeout)
    {
        DateTimeOffset deadline = TimeProvider.System.GetUtcNow() + timeout;
        using var tick = new PeriodicTimer(TimeSpan.FromMilliseconds(25));
        while (!File.Exists(path) && TimeProvider.System.GetUtcNow() < deadline)
        {
            await tick.WaitForNextTickAsync(Ct);
        }

        return File.Exists(path);
    }

    private static async Task<string> ReadAllAsync(ChildCommand command)
    {
        using var reader = new StreamReader(command.Output, Encoding.UTF8, detectEncodingFromByteOrderMarks: false, bufferSize: 1_024, leaveOpen: true);
        return await reader.ReadToEndAsync(Ct);
    }

    [Fact]
    public async Task The_full_rights_search_matches_windows_programs_and_rejects_unknown_ones()
    {
        await using ContainmentFixture fixture = await ContainmentFixture.CreateAsync();
        Assert.True(await FullRightsPrograms.FindsAsync("cmd.exe", fixture.Options, fixture.Record, Ct));
        Assert.False(await FullRightsPrograms.FindsAsync("ag1s-no-such-program.exe", fixture.Options, fixture.Record, Ct));
    }

    [Fact]
    public void A_read_locked_git_config_is_never_returned_under_a_different_workspace()
    {
        string folder = TestManifest.CreateFolder("ag1s-config-race-");
        try
        {
            string first = Path.Combine(folder, "one");
            string second = Path.Combine(folder, "another project");
            string config = ContainedGitConfig.Write(folder, first);
            byte[] initial = File.ReadAllBytes(config);
            using (FileStream keep = File.Open(config, FileMode.Open, FileAccess.Read, FileShare.Read))
            {
                Assert.Equal(config, ContainedGitConfig.Write(folder, first));
                Exception? error = Record.Exception(() => ContainedGitConfig.Write(folder, second));
                Assert.True(error is IOException or UnauthorizedAccessException);
                Assert.Equal(initial, File.ReadAllBytes(config));
                Assert.Equal(config, Assert.Single(Directory.EnumerateFiles(folder)));
            }

            Assert.Equal(config, ContainedGitConfig.Write(folder, second));
            Assert.NotEqual(initial, File.ReadAllBytes(config));
            Assert.Equal(config, Assert.Single(Directory.EnumerateFiles(folder)));
        }
        finally
        {
            TestManifest.DeleteFolder(folder);
        }
    }
}
