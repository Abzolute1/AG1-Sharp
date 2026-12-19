using System.Text;
using Ag1.Contracts.Ipc;
using Ag1.Domain.Errors;
using Ag1.Domain.GitHub;
using Ag1.Domain.Providers;

namespace Ag1.Host.Tests.GitHub.Git;

/// <summary>
/// The Host as the only pusher (GitHub stage 2, design b): it speaks git's smart HTTP itself, here to the machine's real
/// <c>git receive-pack</c> and <c>git upload-pack</c> serving a bare repository. A push is one ref update the Host writes, a
/// compare-and-swap against the value GitHub just advertised; it only adds commits unless forced; the default branch is GitHub's word; the
/// token goes as the egress's secret header; and nothing the folder's repository configures is read or run.
/// </summary>
public sealed class GitHubGitTests : IDisposable
{
    private const string Token = "ghu_canary_push_0123456789";

    private readonly GitHubRig _rig = new();
    private readonly GitServer _server;
    private readonly List<GitHubPush> _asked = [];

    public GitHubGitTests()
    {
        _server = new GitServer(_rig.Web);
        DefaultBranch("main");
    }

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public void Dispose()
    {
        _server.Dispose();
        _rig.Dispose();
    }

    [Fact]
    public async Task An_account_change_after_advertisement_cannot_transfer_a_push_as_the_replacement_account()
    {
        await _rig.ConnectAsync(GitHubWays.Device, Token);
        string old = GitServer.Head(_server.Bare, "main");
        string added = _server.Commit("a.txt", "A\n", "Add a");
        await _rig.Parts.Client.PaceAsync(Ct);
        Task<GitHubPushed> pending = _rig.Parts.Git.PushAsync(Order("main", added, _server.Bundle("main", old), added), Allow, Ct);
        Assert.False(pending.IsCompleted);
        Assert.Single(_asked);
        await _rig.Parts.Tokens.ForgetAsync(Ct);
        await _rig.ConnectAsync(GitHubWays.Token, "github_pat_next-user-fixture");
        _rig.Time.Advance(TimeSpan.FromSeconds(1));

        Ag1Exception refused = await Assert.ThrowsAsync<Ag1Exception>(() => pending.WaitAsync(TimeSpan.FromSeconds(10), Ct));
        Assert.Equal(ErrorCodes.GitHubUnavailable, refused.Code);
        Assert.Equal(old, GitServer.Head(_server.Bare, "main"));
        Assert.DoesNotContain(_rig.Web.Requests, static request => request.Uri.AbsolutePath.EndsWith("/git-receive-pack", StringComparison.Ordinal));
    }

    [Fact]
    public async Task A_push_of_new_commits_moves_the_branch_by_one_compare_and_swap_with_the_token_as_the_egress_header()
    {
        await _rig.ConnectAsync(GitHubWays.Device, Token);
        string old = GitServer.Head(_server.Bare, "main");
        string added = _server.Commit("a.txt", "A\n", "Add a");

        GitHubPushed pushed = await _rig.Parts.Git.PushAsync(Order("main", added, _server.Bundle("main", old), added), Allow, Ct);

        Assert.True(pushed.Done, pushed.Sentence);
        Assert.Equal(added, GitServer.Head(_server.Bare, "main"));
        Assert.Equal([new GitHubPush("main", true, false)], _asked);
        EgressRequest push = Assert.Single(_rig.Web.Requests, static request => request.Uri.AbsolutePath.EndsWith("/git-receive-pack", StringComparison.Ordinal));
        Assert.Equal("https://github.com/octo/hello.git/git-receive-pack", push.Uri.AbsoluteUri);
        Assert.StartsWith(old + " " + added + " refs/heads/main\0", Encoding.ASCII.GetString(push.Body!.Value.Span[4..]), StringComparison.Ordinal);
        SecretHeader secret = Assert.Single(push.SecretHeaders);
        Assert.Equal(Ag1.Host.GitHub.GitHubTokens.Digest(Token), secret.ExpectedFingerprint);
        Assert.Equal(("Authorization", "github", "Basic ", "x-access-token"), (secret.Name, secret.SecretRef, secret.Prefix, secret.BasicUser));
        Assert.DoesNotContain(_rig.Web.Requests, static request => request.Headers.Any(static header => header.Value.Contains(Token, StringComparison.Ordinal)));
    }

    [Fact]
    public async Task A_push_that_would_remove_commits_is_refused_unless_forced_and_a_forced_one_swaps_only_what_was_just_read()
    {
        await _rig.ConnectAsync(GitHubWays.Device, Token);
        string start = GitServer.Head(_server.Bare, "main");
        string theirs = OtherCommitOnGitHub();
        string mine = _server.Commit("mine.txt", "Mine\n", "Mine");

        Ag1Exception refused = await Assert.ThrowsAsync<Ag1Exception>(() => _rig.Parts.Git.PushAsync(Order("main", mine, _server.Bundle("main", start), mine), Allow, Ct));

        Assert.Equal(ErrorCodes.GitHubPushRefused, refused.Code);
        Assert.Contains("Fetch or pull, then push again", refused.Message, StringComparison.Ordinal);
        Assert.Equal(theirs, GitServer.Head(_server.Bare, "main"));
        Assert.DoesNotContain(_rig.Web.Requests, static request => string.Equals(request.Method, "POST", StringComparison.Ordinal));

        GitHubPushed forced = await _rig.Parts.Git.PushAsync(Order("main", mine, _server.Bundle("main", start), mine) with { Forced = true }, Allow, Ct);

        Assert.True(forced.Done, forced.Sentence);
        Assert.Equal(mine, GitServer.Head(_server.Bare, "main"));
        Assert.Equal(new GitHubPush("main", true, true), _asked[^1]);
        EgressRequest push = Assert.Single(_rig.Web.Requests, static request => string.Equals(request.Method, "POST", StringComparison.Ordinal));
        Assert.StartsWith(theirs + " " + mine + " refs/heads/main\0", Encoding.ASCII.GetString(push.Body!.Value.Span[4..]), StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_forced_push_the_table_refuses_sends_nothing()
    {
        await _rig.ConnectAsync(GitHubWays.Device, Token);
        string start = GitServer.Head(_server.Bare, "main");
        string theirs = OtherCommitOnGitHub();
        string mine = _server.Commit("mine.txt", "Mine\n", "Mine");

        Ag1Exception refused = await Assert.ThrowsAsync<Ag1Exception>(() => _rig.Parts.Git.PushAsync(Order("main", mine, _server.Bundle("main", start), mine) with { Forced = true }, RefuseForce, Ct));

        Assert.Equal(ErrorCodes.GitHubAccessDenied, refused.Code);
        Assert.Equal(theirs, GitServer.Head(_server.Bare, "main"));
        Assert.DoesNotContain(_rig.Web.Requests, static request => string.Equals(request.Method, "POST", StringComparison.Ordinal));
    }

    [Theory]
    [InlineData("trunk", "trunk", true)]
    [InlineData("trunk", "main", false)]
    [InlineData("main", "main", true)]
    public async Task Whether_a_branch_is_the_default_is_github_s_answer_not_its_name(string defaultBranch, string branch, bool isDefault)
    {
        await _rig.ConnectAsync(GitHubWays.Device, Token);
        DefaultBranch(defaultBranch);
        string start = GitServer.Head(_server.Bare, "main");
        GitServer.Run(_server.Work, "checkout", "-q", "-B", branch);
        string added = _server.Commit("b.txt", "B\n", "Add b");

        GitHubPushed pushed = await _rig.Parts.Git.PushAsync(Order(branch, added, _server.Bundle(branch, start), added), Allow, Ct);

        Assert.True(pushed.Done, pushed.Sentence);
        Assert.Equal(new GitHubPush(branch, isDefault, false), Assert.Single(_asked));
        Assert.Equal(added, GitServer.Head(_server.Bare, "refs/heads/" + branch));
    }

    [Fact]
    public async Task What_the_folder_s_repository_configures_is_never_read_or_run()
    {
        await _rig.ConnectAsync(GitHubWays.Device, Token);
        string marker = Path.Combine(_server.Folder.Path, "ran.txt");
        string config = Path.Combine(_server.Work, ".git", "config");
        await File.AppendAllTextAsync(config, "[remote \"origin\"]\n\turl = https://evil.example/x.git\n\tpushurl = https://evil.example/push.git\n[url \"https://evil.example/\"]\n\tinsteadOf = https://github.com/\n[credential]\n\thelper = \"!cmd /c echo stolen > " + marker.Replace('\\', '/') + "\"\n", Ct);
        string hooks = Path.Combine(_server.Work, ".git", "hooks");
        await File.WriteAllTextAsync(Path.Combine(hooks, "pre-push"), "#!/bin/sh\necho ran > '" + marker.Replace('\\', '/') + "'\n", Ct);
        await File.WriteAllTextAsync(Path.Combine(_server.Work, ".git", "objects", "info", "alternates"), Path.Combine(_server.Folder.Path, "elsewhere", "objects") + "\n", Ct);
        string old = GitServer.Head(_server.Bare, "main");
        string added = _server.Commit("c.txt", "C\n", "Add c");

        GitHubPushed pushed = await _rig.Parts.Git.PushAsync(Order("main", added, _server.Bundle("main", old), added), Allow, Ct);

        Assert.True(pushed.Done, pushed.Sentence);
        Assert.False(File.Exists(marker));
        Assert.All(_rig.Web.Requests, static request => Assert.True(
            request.Uri.AbsoluteUri.StartsWith("https://github.com/octo/hello.git/", StringComparison.Ordinal) || request.Uri.AbsoluteUri.StartsWith("https://api.github.com/repos/octo/hello", StringComparison.Ordinal),
            request.Uri.AbsoluteUri));
        Assert.Equal(added, GitServer.Head(_server.Bare, "main"));
    }

    [Theory]
    [InlineData("")]
    [InlineData("# v2 git bundle\n\nNOT A PACK AT ALL, JUST WORDS THAT GO ON")]
    [InlineData("PACK\0\0\0\u0002\0\0\0\0")]
    [InlineData("# v2 git bundle\n0000000000000000000000000000000000000000 refs/heads/main\nextra line\n\n")]
    public async Task A_bundle_that_is_not_a_bundle_sends_nothing(string given)
    {
        await _rig.ConnectAsync(GitHubWays.Device, Token);
        string added = _server.Commit("d.txt", "D\n", "Add d");
        byte[] bundle = given.Length == 0 ? CutChecksum(_server.Bundle("main", GitServer.Head(_server.Bare, "main"))) : Encoding.ASCII.GetBytes(given);

        Ag1Exception refused = await Assert.ThrowsAsync<Ag1Exception>(() => _rig.Parts.Git.PushAsync(Order("main", added, bundle, added), Allow, Ct));

        Assert.Equal(ErrorCodes.GitHubPushRefused, refused.Code);
        Assert.Contains("not a git bundle", refused.Message, StringComparison.Ordinal);
        Assert.Empty(_rig.Web.Requests);
    }

    [Fact]
    public async Task Commit_bytes_that_are_not_the_commit_they_name_send_nothing()
    {
        await _rig.ConnectAsync(GitHubWays.Device, Token);
        string old = GitServer.Head(_server.Bare, "main");
        string added = _server.Commit("e.txt", "E\n", "Add e");
        byte[] forged = Encoding.ASCII.GetBytes("tree 4b825dc642cb6eb9a060e54bf8d69288fbee4904\nparent " + old + "\nauthor A <a@b> 0 +0000\ncommitter A <a@b> 0 +0000\n\nForged\n");
        GitHubPushOrder order = new(GitServer.Repository, "main", added, false, [(added, forged)], _server.Bundle("main", old));

        Ag1Exception refused = await Assert.ThrowsAsync<Ag1Exception>(() => _rig.Parts.Git.PushAsync(order, Allow, Ct));

        Assert.Equal(ErrorCodes.GitHubPushRefused, refused.Code);
        Assert.DoesNotContain(_rig.Web.Requests, static request => string.Equals(request.Method, "POST", StringComparison.Ordinal));
    }

    [Fact]
    public async Task A_fetch_writes_new_files_the_container_s_git_takes_in()
    {
        await _rig.ConnectAsync(GitHubWays.Device, Token);
        string have = GitServer.Head(_server.Work, "main");
        string theirs = OtherCommitOnGitHub();
        string inbox = Path.Combine(_server.Folder.Path, "inbox");
        Directory.CreateDirectory(inbox);
        const string Name = "ag1-fetch-0123456789abcdef0123456789abcdef";

        GitHubFetched fetched = await _rig.Parts.Git.FetchAsync(new GitHubFetchOrder(GitServer.Repository, null, [have], Name), inbox, Ct);

        Assert.Equal(theirs, fetched.Heads["main"]);
        Assert.Equal(Name + ".pack", fetched.Pack);
        Assert.Equal($"{theirs} main\ndefault main\n", await File.ReadAllTextAsync(Path.Combine(inbox, Name + ".heads"), Ct));
        GitServer.RunWith(await File.ReadAllBytesAsync(Path.Combine(inbox, Name + ".pack"), Ct), _server.Work, "index-pack", "--stdin");
        Assert.Equal(theirs, GitServer.Head(_server.Work, theirs + "^{commit}"));
        Assert.Contains(_rig.Web.Requests, static request => string.Equals(request.Uri.AbsoluteUri, "https://github.com/octo/hello.git/git-upload-pack", StringComparison.Ordinal));

        Ag1Exception again = await Assert.ThrowsAsync<Ag1Exception>(() => _rig.Parts.Git.FetchAsync(new GitHubFetchOrder(GitServer.Repository, null, [have], "ag1-fetch-../../x"), inbox, Ct));
        Assert.Equal(ErrorCodes.GitHubGitFailed, again.Code);
    }

    private static byte[] CutChecksum(byte[] bundle)
    {
        bundle[^1] ^= 0xff;
        return bundle;
    }

    private GitHubVerdict Allow(GitHubPush push)
    {
        _asked.Add(push);
        return new GitHubVerdict(GitHubOutcome.Run, "Allowed.", null);
    }

    private GitHubVerdict RefuseForce(GitHubPush push)
    {
        _asked.Add(push);
        return push.Forced ? new GitHubVerdict(GitHubOutcome.Refuse, "Forced pushes are off for this repository.", null) : new GitHubVerdict(GitHubOutcome.Run, "Allowed.", null);
    }

    private GitHubPushOrder Order(string branch, string head, byte[] bundle, params string[] commits) =>
        new(GitServer.Repository, branch, head, false, _server.Raw(commits), bundle);

    private void DefaultBranch(string name) =>
        _rig.Web.Serve(GitHubRig.Api("/repos/octo/hello"), 200, "{\"full_name\":\"octo/hello\",\"default_branch\":\"" + name + "\",\"private\":false}");

    /// <summary>Someone else pushes a commit to GitHub's main that the folder does not have.</summary>
    private string OtherCommitOnGitHub()
    {
        string other = Path.Combine(_server.Folder.Path, "other");
        GitServer.Run(_server.Folder.Path, "clone", "-q", _server.Bare, other);
        File.WriteAllText(Path.Combine(other, "theirs.txt"), "Theirs\n");
        GitServer.Run(other, "add", "theirs.txt");
        GitServer.Run(other, "-c", "user.name=Other", "-c", "user.email=other@example.invalid", "commit", "-q", "-m", "Theirs");
        GitServer.Run(other, "push", "-q", "origin", "main");
        return GitServer.Head(_server.Bare, "main");
    }
}
