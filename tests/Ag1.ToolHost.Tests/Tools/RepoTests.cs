using System.Diagnostics;
using System.Text;
using Ag1.Contracts.Tools;
using Ag1.Domain.Containment;
using Ag1.Domain.Errors;
using Ag1.Domain.Primitives;
using Ag1.Domain.StateMachines;
using Ag1.Domain.Tools;
using Ag1.ToolHost.Tests.Support;
using Ag1.Tools.Data;
using Ag1.Tools.Text;

namespace Ag1.ToolHost.Tests.Tools;

/// <summary>
/// The tool host's <c>repo</c> (design spec P4.4 contract 17; plan revision 49, E1 to E3), run against a real
/// repository with the machine's own <c>git.exe</c>, pinned as the Host pins a program: each action reads the
/// repository; a path that looks like an option stays a path; the repository's own configuration cannot run a hook,
/// a pager, an external diff or a text conversion; without a pinned git nothing runs.
/// </summary>
[Collection(GitProcesses.Name)]
public sealed class RepoTests : IDisposable
{
    private static readonly string Git = FindGit();

    private readonly ToolBench _bench = new();

    public RepoTests()
    {
        _bench.Configured = [.. ToolBench.Interpreters, ToolBench.Identify("program:git.exe", Git)];
        _bench.Files.Write("notes.txt", "first line\n");
        GitOutside("init", "--quiet");
        GitOutside("add", "notes.txt");
        GitOutside("-c", "user.name=Test", "-c", "user.email=test@example.invalid", "commit", "--quiet", "-m", "First commit");
        _bench.Files.Write("notes.txt", "first line\nsecond line\n");
    }

    // git writes its objects read-only; the test manifest's delete makes them writable first (plan revision 50).
    public void Dispose() => _bench.Dispose();

    [Fact]
    public async Task Each_action_reads_the_repository_and_changes_nothing()
    {
        RepoData status = await RunAsync("""{"action":"status"}""");
        RepoData diff = await RunAsync("""{"action":"diff","path":"notes.txt"}""");
        RepoData log = await RunAsync("""{"action":"log","max":5}""");
        RepoData show = await RunAsync("""{"action":"show","rev":"HEAD"}""");
        RepoData blame = await RunAsync("""{"action":"blame","path":"notes.txt"}""");

        Assert.Contains(" M notes.txt", status.Head, StringComparison.Ordinal);
        Assert.Contains("+second line", diff.Head, StringComparison.Ordinal);
        Assert.Contains("First commit", log.Head, StringComparison.Ordinal);
        Assert.Contains("+first line", show.Head, StringComparison.Ordinal);
        Assert.Contains("first line", blame.Head, StringComparison.Ordinal);
        Assert.Equal("first line\nsecond line\n", await File.ReadAllTextAsync(Path.Combine(_bench.Files.Root, "notes.txt"), TestContext.Current.CancellationToken));
    }

    [Fact]
    public async Task Simultaneous_short_history_reads_keep_every_byte_of_the_same_commit()
    {
        const string History = """{"action":"log","max":1}""";
        RepoData expected = await RunAsync(History);
        Assert.Contains("First commit", expected.Head, StringComparison.Ordinal);
        RepoData[] histories = await Task.WhenAll(RunAsync(History), RunAsync(History), RunAsync(History));
        Assert.All(histories, history => Assert.Equal(expected, history));
    }

    [Fact]
    public async Task Output_beyond_8_MiB_stops_git_and_the_result_shows_its_start()
    {
        _bench.Files.Write("notes.txt", string.Concat(Enumerable.Repeat("a changed line of some length\n", 320_000)));

        ToolRun run = await _bench.RunAsync("repo", """{"action":"diff"}""", ContainmentTier.ReadOnly);

        RepoData data = run.Data<RepoData>();
        Assert.Equal((ToolStatus.OutputLimit, (int?)null, ErrorCodes.ToolOutputLimit.Value), (run.Status, run.ExitCode, run.ErrorCode));
        Assert.True(data.OutputLimit);
        Assert.True(data.OutputBytes > ToolOutputChunk.MaxCommandBytes);
        Assert.Equal(ToolOutputChunk.MaxCommandBytes, run.Receipt.FindStream(ToolStreams.Output)!.Bytes);
        Assert.StartsWith("diff --git", data.Head, StringComparison.Ordinal);
        Assert.Contains("git exceeded its 8 MiB output limit", run.Text, StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_path_that_looks_like_an_option_stays_a_path()
    {
        ToolRun run = await _bench.RunAsync("repo", """{"action":"blame","path":"--output=evil.txt"}""", ContainmentTier.ReadOnly);

        Assert.NotEqual(0, run.Data<RepoData>().ExitCode);
        Assert.False(File.Exists(Path.Combine(_bench.Files.Root, "evil.txt")));
    }

    [Fact]
    public async Task The_repositorys_own_configuration_runs_no_program()
    {
        // A pager, an external diff, a text conversion and a hook, each of which would write a marker if it ran.
        string marker = Path.Combine(_bench.Files.Outside, "ran.txt");
        string command = "cmd /c echo ran > \"" + marker.Replace("\\", "/", StringComparison.Ordinal) + "\"";
        GitOutside("config", "core.pager", command);
        GitOutside("config", "diff.external", command);
        GitOutside("config", "diff.marked.textconv", command);
        GitOutside("config", "core.hooksPath", ".githooks");
        _bench.Files.Write(".gitattributes", "*.txt diff=marked\n");
        _bench.Files.Write(".githooks/post-index-change", "#!/bin/sh\n" + command + "\n");

        await RunAsync("""{"action":"diff"}""");
        await RunAsync("""{"action":"log","max":1}""");
        await RunAsync("""{"action":"show","rev":"HEAD"}""");
        await RunAsync("""{"action":"status"}""");

        Assert.False(File.Exists(marker));
    }

    [Fact]
    public async Task Without_a_pinned_git_or_with_another_file_nothing_runs()
    {
        _bench.Configured = ToolBench.Interpreters;
        ToolRun unpinned = await _bench.RunAsync("repo", """{"action":"status"}""", ContainmentTier.ReadOnly);
        InterpreterIdentity real = ToolBench.Identify("program:git.exe", Git);
        _bench.Configured = [.. ToolBench.Interpreters, real with { Size = real.Size + 1 }];
        ToolRun swapped = await _bench.RunAsync("repo", """{"action":"status"}""", ContainmentTier.ReadOnly);
        ToolRun hostile = await _bench.RunAsync("repo", """{"action":"show","rev":"--output=evil.txt"}""", ContainmentTier.ReadOnly);

        Assert.Equal((ToolStatus.Failed, ErrorCodes.VerifierUnavailable.Value), (unpinned.Status, unpinned.ErrorCode));
        Assert.Equal((ToolStatus.Failed, ErrorCodes.ExecutableRefused.Value), (swapped.Status, swapped.ErrorCode));
        Assert.Equal((ToolStatus.Failed, ErrorCodes.ToolArgumentsInvalid.Value), (hostile.Status, hostile.ErrorCode));
    }

    private static string FindGit()
    {
        string[] candidates =
        [
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "Git", "mingw64", "bin", "git.exe"),
            .. (Environment.GetEnvironmentVariable("PATH") ?? string.Empty).Split(';', StringSplitOptions.RemoveEmptyEntries).Select(static directory => Path.Combine(directory, "git.exe")),
        ];
        return candidates.FirstOrDefault(File.Exists) ?? throw new InvalidOperationException("These tests read a real repository with the machine's git.exe, and none was found.");
    }

    private async Task<RepoData> RunAsync(string arguments)
    {
        ToolRun run = await _bench.RunAsync("repo", arguments, ContainmentTier.ReadOnly);
        Assert.True(run.Status == ToolStatus.Succeeded, $"{arguments}: {run.Status} {run.ErrorCode} {run.Text}");
        Assert.Equal(EffectCertainty.None, run.Receipt.Effect);
        RepoData result = run.Data<RepoData>();
        Assert.Equal(0, run.ExitCode);
        Assert.Equal(0, result.ExitCode);
        Assert.True(result.OutputBytes > 0, arguments);
        byte[] output = run.Streams[ToolStreams.Output];
        Assert.Equal(output.LongLength, result.OutputBytes);
        Assert.Equal(ExpectedDigest.Hex(Sha256Digest.Compute(output)), result.OutputSha256);
        Assert.Equal(Encoding.UTF8.GetString(output), result.Head);
        return result;
    }

    private void GitOutside(params string[] arguments)
    {
        var start = new ProcessStartInfo(Git) { WorkingDirectory = _bench.Files.Root, RedirectStandardOutput = true, RedirectStandardError = true, UseShellExecute = false };
        foreach (string argument in arguments)
        {
            start.ArgumentList.Add(argument);
        }

        start.Environment["GIT_CONFIG_NOSYSTEM"] = "1";
        start.Environment["GIT_CONFIG_GLOBAL"] = "NUL";
        using Process git = Process.Start(start)!;
        git.WaitForExit();
        Assert.True(git.ExitCode == 0, "git " + string.Join(' ', arguments) + ": " + git.StandardError.ReadToEnd());
    }
}
