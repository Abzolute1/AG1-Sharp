using System.Diagnostics;
using System.Text;
using System.Text.Json;
using Ag1.Domain.Containment;
using Ag1.Domain.Errors;
using Ag1.Domain.StateMachines;
using Ag1.Domain.Tools;
using Ag1.ToolHost.Tests.Support;
using Ag1.ToolHost.Tools.GitWire;

namespace Ag1.ToolHost.Tests.Tools;

/// <summary>
/// The tool host's <c>gitwire</c> (GitHub stage 2), the git half of the <c>github</c> tool's push, fetch, pull and clone, run against real
/// repositories with the machine's own <c>git.exe</c> pinned as the Host pins it: what a push sends is read as the commits' own bytes and a
/// bundle of them; what a fetch brought is taken from the scratch folder, moves <c>origin</c>'s branches, and for a pull moves the branch
/// forward only when nothing would be lost, for a clone checks out the default branch; the repository's hooks never run; both files go.
/// </summary>
public sealed class GitWireTests : IDisposable
{
    private const string Name = "ag1-fetch-0123456789abcdef0123456789abcdef";

    private static readonly string Git = FindGit();

    private readonly ToolBench _bench = new();

    public GitWireTests()
    {
        _bench.Configured = [.. ToolBench.Interpreters, ToolBench.Identify("program:git.exe", Git)];
        Directory.CreateDirectory(Scratch);
    }

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    /// <summary>GitHub's side.</summary>
    private string Bare => Path.Combine(_bench.Files.Outside, "hello.git");

    /// <summary>Where the Host writes a fetch's files.</summary>
    private string Scratch => Path.Combine(_bench.Files.Outside, "scratch-t2");

    private string Marker => Path.Combine(_bench.Files.Outside, "ran.txt");

    public void Dispose()
    {
        foreach (string file in Directory.EnumerateFiles(_bench.Files.Outside, "*", SearchOption.AllDirectories))
        {
            File.SetAttributes(file, FileAttributes.Normal);
        }

        _bench.Dispose();
    }

    [Fact]
    public async Task Outgoing_reads_the_commits_github_lacks_as_their_bytes_and_a_bundle_and_names_the_files()
    {
        Init(_bench.Files.Root);
        string first = Commit(_bench.Files.Root, "readme.md", "Hello\n", "First commit");
        Run(_bench.Files.Root, "update-ref", "refs/remotes/origin/main", first);
        Run(_bench.Files.Root, "checkout", "-q", "-b", "feature");
        string second = Commit(_bench.Files.Root, "src/a.txt", "a\n", "Add a");
        string third = Commit(_bench.Files.Root, "src/b.txt", "b\n", "Add b");

        ToolRun run = await _bench.RunAsync(GitWireTool.ToolName, """{"op":"outgoing","branch":"feature"}""", ContainmentTier.ReadOnly);

        Assert.True(run.Status == ToolStatus.Succeeded, run.Text);
        Assert.Equal(EffectCertainty.None, run.Receipt.Effect);
        JsonElement data = run.Receipt.Data;
        Assert.Equal(("feature", third, 2, 2), (data.GetProperty("branch").GetString(), data.GetProperty("head").GetString(), data.GetProperty("commits").GetInt32(), data.GetProperty("files").GetInt32()));
        Assert.Equal("src/a.txt src/b.txt", string.Join(' ', data.GetProperty("changed").EnumerateArray().Select(static file => file.GetString()!).Order(StringComparer.Ordinal)));
        string commits = Encoding.UTF8.GetString(run.Streams["commits"]);
        Assert.Contains(second + " commit ", commits, StringComparison.Ordinal);
        Assert.Contains(third + " commit ", commits, StringComparison.Ordinal);
        Assert.DoesNotContain(first + " commit ", commits, StringComparison.Ordinal);

        // The stream is a bundle git itself accepts, needing exactly what GitHub has.
        string bundle = Path.Combine(_bench.Files.Outside, "out.bundle");
        await File.WriteAllBytesAsync(bundle, run.Streams["pack"], Ct);
        Assert.StartsWith("# v", Encoding.ASCII.GetString(run.Streams["pack"], 0, 3), StringComparison.Ordinal);
        Assert.Contains("refs/heads/feature", Encoding.UTF8.GetString(Run(_bench.Files.Root, "bundle", "list-heads", bundle)), StringComparison.Ordinal);
    }

    [Fact]
    public async Task Outgoing_with_nothing_new_sends_no_pack_and_haves_lists_the_folders_commits()
    {
        Init(_bench.Files.Root);
        string first = Commit(_bench.Files.Root, "readme.md", "Hello\n", "First commit");
        Run(_bench.Files.Root, "update-ref", "refs/remotes/origin/main", first);

        ToolRun outgoing = await _bench.RunAsync(GitWireTool.ToolName, """{"op":"outgoing"}""", ContainmentTier.ReadOnly);
        ToolRun haves = await _bench.RunAsync(GitWireTool.ToolName, """{"op":"haves"}""", ContainmentTier.ReadOnly);

        Assert.True(outgoing.Status == ToolStatus.Succeeded, outgoing.Text);
        Assert.Equal(("main", 0), (outgoing.Receipt.Data.GetProperty("branch").GetString(), outgoing.Receipt.Data.GetProperty("commits").GetInt32()));
        Assert.False(outgoing.Streams.ContainsKey("pack"));
        Assert.Equal(first, Assert.Single(haves.Receipt.Data.GetProperty("haves").EnumerateArray()).GetString());
    }

    [Fact]
    public async Task A_fetch_moves_origins_branches_runs_no_hook_and_deletes_both_files()
    {
        (string first, string second) = GitHubAhead();
        Run(_bench.Files.Outside, "clone", "-q", Bare, _bench.Files.Root);
        Run(_bench.Files.Root, "update-ref", "refs/remotes/origin/main", first);
        Run(_bench.Files.Root, "reset", "-q", "--hard", first);
        PlantHooks();
        await HostWritesAsync(Pack("main", "^" + first), $"{second} main\ndefault main\n");

        ToolRun run = await IncomingAsync("fetch");

        Assert.True(run.Status == ToolStatus.Succeeded, run.Text);
        Assert.Equal(EffectCertainty.None, run.Receipt.Effect);
        Assert.Equal(second, Head(_bench.Files.Root, "refs/remotes/origin/main"));
        Assert.Equal(first, Head(_bench.Files.Root, "HEAD"));
        Assert.Contains("Fetched 1 branch of octo/hello into origin.", run.Receipt.Data.GetProperty("text").GetString(), StringComparison.Ordinal);
        Assert.Equal("web:github", run.Receipt.Data.GetProperty("source").GetString());
        Assert.False(File.Exists(Marker));
        Assert.Empty(Directory.EnumerateFiles(Scratch));
    }

    [Fact]
    public async Task A_pull_moves_the_branch_forward_and_never_over_commits_of_its_own()
    {
        (string first, string second) = GitHubAhead();
        Run(_bench.Files.Outside, "clone", "-q", Bare, _bench.Files.Root);
        Run(_bench.Files.Root, "reset", "-q", "--hard", first);
        Run(_bench.Files.Root, "update-ref", "refs/remotes/origin/main", first);
        PlantHooks();
        await HostWritesAsync(Pack("main", "^" + first), $"{second} main\ndefault main\n");

        ToolRun pulled = await IncomingAsync("pull");

        Assert.True(pulled.Status == ToolStatus.Succeeded, pulled.Text);
        Assert.Equal(EffectCertainty.Committed, pulled.Receipt.Effect);
        Assert.Equal(second, Head(_bench.Files.Root, "HEAD"));
        Assert.Equal("Second\n", await File.ReadAllTextAsync(Path.Combine(_bench.Files.Root, "readme.md"), Ct));
        Assert.False(File.Exists(Marker));

        // A commit of the folder's own that GitHub does not have: the branch stays where it is.
        Run(_bench.Files.Root, "reset", "-q", "--hard", first);
        string own = Commit(_bench.Files.Root, "own.txt", "mine\n", "Own commit");
        await HostWritesAsync(Pack("main"), $"{second} main\n");
        ToolRun held = await IncomingAsync("pull");

        Assert.True(held.Status == ToolStatus.Succeeded, held.Text);
        Assert.Equal(own, Head(_bench.Files.Root, "HEAD"));
        Assert.Contains("main has commits origin/main does not, so it was not moved", held.Receipt.Data.GetProperty("text").GetString(), StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_clone_makes_the_repository_names_origin_and_checks_out_the_default_branch()
    {
        (_, string second) = GitHubAhead();
        Run(Bare, "branch", "other", "main~1");
        await HostWritesAsync(Pack("main", "other"), $"{second} main\n{Head(Bare, "other")} other\ndefault main\n");

        ToolRun run = await IncomingAsync("clone");

        Assert.True(run.Status == ToolStatus.Succeeded, run.Text);
        Assert.Equal(second, Head(_bench.Files.Root, "HEAD"));
        Assert.Equal("Second\n", await File.ReadAllTextAsync(Path.Combine(_bench.Files.Root, "readme.md"), Ct));
        Assert.Equal("https://github.com/octo/hello.git", Encoding.UTF8.GetString(Run(_bench.Files.Root, "remote", "get-url", "origin")).Trim());
        Assert.Equal("origin/main", Encoding.UTF8.GetString(Run(_bench.Files.Root, "rev-parse", "--abbrev-ref", "main@{upstream}")).Trim());
        Assert.NotNull(HeadOrNull(_bench.Files.Root, "refs/remotes/origin/other"));
        Assert.Contains("It is this chat's repository now", run.Receipt.Data.GetProperty("text").GetString(), StringComparison.Ordinal);
        Assert.Empty(Directory.EnumerateFiles(Scratch));

        // Into a repository already there, a clone is refused.
        await HostWritesAsync(Pack("main"), $"{second} main\n");
        ToolRun again = await IncomingAsync("clone");
        Assert.Equal((ToolStatus.Failed, ErrorCodes.ToolArgumentsInvalid.Value), (again.Status, again.ErrorCode));
    }

    [Fact]
    public async Task Outside_a_containers_scratch_folder_or_with_another_name_nothing_is_taken_in()
    {
        Init(_bench.Files.Root);
        string first = Commit(_bench.Files.Root, "readme.md", "Hello\n", "First commit");

        ToolRun outside = await _bench.RunAsync(GitWireTool.ToolName, $$"""{"op":"incoming","mode":"fetch","name":"{{Name}}","repository":"octo/hello"}""", ContainmentTier.Write, more: new GitWireTool(static () => null));
        ToolRun named = await _bench.RunAsync(GitWireTool.ToolName, """{"op":"incoming","mode":"fetch","name":"..\\..\\x","repository":"octo/hello"}""", ContainmentTier.Write, more: new GitWireTool(() => Scratch));

        Assert.Equal((ToolStatus.Failed, ErrorCodes.GitHubGitFailed.Value), (outside.Status, outside.ErrorCode));
        Assert.Equal((ToolStatus.Failed, ErrorCodes.ToolArgumentsInvalid.Value), (named.Status, named.ErrorCode));
        Assert.Equal(first, Head(_bench.Files.Root, "HEAD"));

        // This process runs in no container: its own profile's folder is never taken for a scratch folder.
        Assert.Null(GitWireIncoming.Scratch());
    }

    private Task<ToolRun> IncomingAsync(string mode) =>
        _bench.RunAsync(GitWireTool.ToolName, $$"""{"op":"incoming","mode":"{{mode}}","name":"{{Name}}","repository":"octo/hello"}""", ContainmentTier.Write, more: new GitWireTool(() => Scratch));

    /// <summary>GitHub's repository with two commits on main; answers them.</summary>
    private (string First, string Second) GitHubAhead()
    {
        string work = Path.Combine(_bench.Files.Outside, "upstream");
        Run(_bench.Files.Outside, "init", "-q", "--bare", "-b", "main", Bare);
        Init(work);
        string first = Commit(work, "readme.md", "Hello\n", "First commit");
        string second = Commit(work, "readme.md", "Second\n", "Second commit");
        Run(work, "push", "-q", Bare, "main");
        return (first, second);
    }

    /// <summary>A pack of <paramref name="revisions"/> from GitHub's repository, as the Host fetches it.</summary>
    private byte[] Pack(params string[] revisions) =>
        Start(Bare, Encoding.ASCII.GetBytes(string.Join('\n', revisions) + "\n"), "pack-objects", "--revs", "--stdout", "-q").Output;

    private async Task HostWritesAsync(byte[] pack, string heads)
    {
        await File.WriteAllBytesAsync(Path.Combine(Scratch, Name + ".pack"), pack, Ct);
        await File.WriteAllTextAsync(Path.Combine(Scratch, Name + ".heads"), heads, Ct);
    }

    /// <summary>Hooks in the folder's repository that would write the marker if git ran them; one is shown to run outside.</summary>
    private void PlantHooks()
    {
        Directory.CreateDirectory(Path.Combine(_bench.Files.Root, ".git", "hooks"));
        string script = "#!/bin/sh\necho ran > \"" + Marker.Replace('\\', '/') + "\"\n";
        foreach (string hook in (ReadOnlySpan<string>)["reference-transaction", "post-checkout", "post-merge", "post-index-change"])
        {
            File.WriteAllText(Path.Combine(_bench.Files.Root, ".git", "hooks", hook), script);
        }

        Run(_bench.Files.Root, "update-ref", "refs/heads/probe", "HEAD");
        Assert.True(File.Exists(Marker), "The planted hook does not run even outside, so it proves nothing.");
        Run(_bench.Files.Root, "update-ref", "-d", "refs/heads/probe");
        File.Delete(Marker);
    }

    private static void Init(string directory)
    {
        Directory.CreateDirectory(directory);
        Run(directory, "init", "-q", "-b", "main");
    }

    private static string Commit(string directory, string file, string content, string message)
    {
        string path = Path.Combine(directory, file);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, content);
        Run(directory, "add", file);
        Run(directory, "-c", "user.name=Test", "-c", "user.email=test@example.invalid", "commit", "-q", "-m", message);
        return Head(directory, "HEAD");
    }

    private static string Head(string directory, string name) => HeadOrNull(directory, name) ?? throw new InvalidOperationException(name + " names nothing in " + directory);

    private static string? HeadOrNull(string directory, string name)
    {
        (int exit, byte[] output) = Start(directory, null, "rev-parse", "--verify", "-q", name);
        return exit == 0 ? Encoding.ASCII.GetString(output).Trim() : null;
    }

    private static byte[] Run(string directory, params string[] arguments)
    {
        (int exit, byte[] output) = Start(directory, null, arguments);
        Assert.True(exit == 0, "git " + string.Join(' ', arguments) + " failed");
        return output;
    }

    private static (int Exit, byte[] Output) Start(string directory, byte[]? input, params string[] arguments)
    {
        var start = new ProcessStartInfo(Git) { WorkingDirectory = directory, RedirectStandardInput = true, RedirectStandardOutput = true, UseShellExecute = false };
        foreach (string argument in arguments)
        {
            start.ArgumentList.Add(argument);
        }

        start.Environment["GIT_CONFIG_NOSYSTEM"] = "1";
        start.Environment["GIT_CONFIG_GLOBAL"] = "NUL";
        start.Environment["GIT_TERMINAL_PROMPT"] = "0";
        using Process git = Process.Start(start)!;
        using var output = new MemoryStream();
        if (input is not null)
        {
            git.StandardInput.BaseStream.Write(input);
        }

        git.StandardInput.Close();
        git.StandardOutput.BaseStream.CopyTo(output);
        git.WaitForExit();
        return (git.ExitCode, output.ToArray());
    }

    private static string FindGit()
    {
        string[] candidates =
        [
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "Git", "mingw64", "bin", "git.exe"),
            .. (Environment.GetEnvironmentVariable("PATH") ?? string.Empty).Split(';', StringSplitOptions.RemoveEmptyEntries).Select(static directory => Path.Combine(directory, "git.exe")),
        ];
        return candidates.FirstOrDefault(File.Exists) ?? throw new InvalidOperationException("These tests use a real repository with the machine's git.exe, and none was found.");
    }
}
