using System.Text;
using Ag1.Contracts.Ipc;
using Ag1.Domain.Errors;
using Ag1.Domain.GitHub;
using Ag1.Domain.Providers;
using Ag1.Host.Egress;
using Ag1.Host.GitHub;
using Ag1.Host.GitHub.Git;

namespace Ag1.Host.Tests.GitHub.Git;

/// <summary>
/// The Host's other parts of GitHub stage 2: GitHub's refusals of a push in plain words with the next step; the bundle read as untrusted;
/// the endpoints the new actions need, each for its class only, and the one GraphQL body; a job's log followed to GitHub's storage alone,
/// without the token; waiting for checks inside the Host; and a second between changing requests.
/// </summary>
public sealed class GitHubStageTwoTests : IDisposable
{
    private readonly GitHubRig _rig = new();

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public void Dispose() => _rig.Dispose();

    [Theory]
    [InlineData("protected branch hook declined", "remote: error: GH006: Protected branch update failed for refs/heads/main.", "is a protected branch", "open a pull request")]
    [InlineData("push declined due to repository rule violations", "remote: error: GH013: Repository rule violations found for refs/heads/main.", "A ruleset of", "ask the repository's owner")]
    [InlineData("refusing to allow a GitHub App to create or update workflow `.github/workflows/ci.yml` without `workflows` permission", "", "workflow files", "Take the workflow change out")]
    [InlineData("pre-receive hook declined", "remote: error: GH001: Large files detected. You may want to try Git Large File Storage", "larger than GitHub's limit of 100 MB", "Git LFS")]
    [InlineData("push declined due to email privacy restrictions", "remote: error: GH007: Your push would publish a private email address.", "private email address", "no-reply address")]
    [InlineData("stale info", "", "changed while pushing", "Fetch or pull, then push again")]
    [InlineData("something new", "", "GitHub refused the push to main", "Nothing on GitHub was changed")]
    public void Each_refusal_of_a_push_is_said_plainly_with_the_next_step(string reason, string said, string what, string next)
    {
        string sentence = GitPushWords.Refused("octo/hello", "main", reason, said);

        Assert.Contains(what, sentence, StringComparison.Ordinal);
        Assert.Contains(next, sentence, StringComparison.Ordinal);
        Assert.DoesNotContain("!", sentence, StringComparison.Ordinal);
    }

    [Fact]
    public void A_v3_bundle_of_sha1_objects_gives_its_pack_and_any_other_capability_is_refused()
    {
        byte[] pack = GitHubGit.EmptyPack();
        byte[] v3 = [.. Encoding.ASCII.GetBytes("# v3 git bundle\n@object-format=sha1\n" + new string('a', 40) + " refs/heads/main\n\n"), .. pack];
        byte[] other = [.. Encoding.ASCII.GetBytes("# v3 git bundle\n@object-format=sha256\n\n"), .. pack];
        byte[] filtered = [.. Encoding.ASCII.GetBytes("# v2 git bundle\n@filter=blob:none\n\n"), .. pack];

        Assert.Equal(pack, GitBundle.PackOf(v3).ToArray());
        Assert.Throws<InvalidDataException>(() => GitBundle.PackOf(other));
        Assert.Throws<InvalidDataException>(() => GitBundle.PackOf(filtered));
    }

    [Theory]
    [InlineData("GET", "/search/issues?q=repo%3Aocto%2Fhello%20bug", GitHubActionClass.Read, true)]
    [InlineData("GET", "/repos/octo/hello/compare/abc...def", GitHubActionClass.Read, true)]
    [InlineData("PATCH", "/repos/octo/hello/issues/3", GitHubActionClass.Comment, true)]
    [InlineData("PATCH", "/repos/octo/hello/issues/3", GitHubActionClass.Merge, false)]
    [InlineData("POST", "/repos/octo/hello/pulls/3/requested_reviewers", GitHubActionClass.PullRequest, true)]
    [InlineData("POST", "/graphql", GitHubActionClass.PullRequest, true)]
    [InlineData("POST", "/graphql", GitHubActionClass.Comment, false)]
    [InlineData("PATCH", "/repos/octo/hello/pulls/3", GitHubActionClass.Merge, true)]
    [InlineData("POST", "/repos/octo/hello/pulls/3/reviews", GitHubActionClass.PullRequest, false)]
    [InlineData("DELETE", "/repos/octo/hello/git/refs/heads/main", GitHubActionClass.Push, false)]
    [InlineData("POST", "/repos/octo/hello/git/refs", GitHubActionClass.Push, false)]
    [InlineData("PUT", "/repos/octo/hello/collaborators/mona", GitHubActionClass.Comment, false)]
    [InlineData("POST", "/user/repos", GitHubActionClass.Comment, false)]
    public void The_endpoints_list_has_what_the_actions_need_for_their_class_alone(string method, string path, GitHubActionClass actionClass, bool allowed)
    {
        Exception? refused = Record.Exception(() => GitHubEndpoints.Check(method, path, actionClass));

        Assert.Equal(allowed, refused is null);
    }

    [Fact]
    public void The_one_graphql_body_is_the_ready_mutation_with_a_node_id_and_nothing_else()
    {
        static GitHubRequest Ready(string body) => new("POST", "/graphql", GitHubRequest.Json, Encoding.UTF8.GetBytes(body), GitHubActionClass.PullRequest, "ready", "octo/hello");
        string query = System.Text.Json.JsonEncodedText.Encode(GitHubRequest.ReadyMutation).ToString();

        Assert.True(GitHubApi.IsReady(Ready("{\"query\":\"" + query + "\",\"variables\":{\"id\":\"PR_kwDOAB1\"}}")));
        Assert.False(GitHubApi.IsReady(Ready("{\"query\":\"mutation{deleteRepository(input:{repositoryId:\\\"R_1\\\"}){clientMutationId}}\",\"variables\":{\"id\":\"PR_1\"}}")));
        Assert.False(GitHubApi.IsReady(Ready("{\"query\":\"" + query + "\",\"variables\":{\"id\":\"PR_1\",\"other\":1}}")));
        Assert.False(GitHubApi.IsReady(Ready("{\"query\":\"" + query + "\",\"variables\":{\"id\":\"PR 1\"}}")));
        Assert.False(GitHubApi.IsReady(Ready("{\"query\":\"" + query + "\",\"variables\":{\"id\":\"PR_1\"},\"operationName\":\"x\"}")));
        Assert.False(GitHubApi.IsReady(Ready("{\"query\":\"" + query + "\",\"variables\":{\"id\":\"PR_1\"}}") with { Repository = null }));
    }

    [Fact]
    public async Task A_job_log_is_followed_to_github_storage_without_the_token_and_nowhere_else()
    {
        await _rig.ConnectAsync(GitHubWays.Device, "ghu_canary_log");
        const string Storage = "https://productionresultssa7.blob.core.windows.net/actions-results/x/logs.txt?sig=abc";
        _rig.Web.Serve(GitHubRig.Api("/repos/octo/hello/actions/jobs/5/logs"), 302, string.Empty, ("Location", Storage));
        _rig.Web.Serve(Storage, 200, "2026-12-03T10:00:00.0000000Z ##[error]Build failed\n");
        _rig.Web.Serve(GitHubRig.Api("/repos/octo/hello/actions/jobs/6/logs"), 302, string.Empty, ("Location", "https://evil.example/logs.txt"));

        GitHubAnswer log = await _rig.Parts.Client.SendAsync("GET", "/repos/octo/hello/actions/jobs/5/logs", GitHubRequest.Json, null, GitHubActionClass.Read, "octo/hello", Ct);
        GitHubAnswer elsewhere = await _rig.Parts.Client.SendAsync("GET", "/repos/octo/hello/actions/jobs/6/logs", GitHubRequest.Json, null, GitHubActionClass.Read, "octo/hello", Ct);

        Assert.Equal(200, log.Status);
        Assert.Contains("Build failed", Encoding.UTF8.GetString(log.Body), StringComparison.Ordinal);
        EgressRequest followed = Assert.Single(_rig.Web.Requests, static request => request.Uri.Host.EndsWith("windows.net", StringComparison.Ordinal));
        Assert.Empty(followed.SecretHeaders);
        Assert.False(elsewhere.Succeeded);
        Assert.Contains("not its log storage", elsewhere.Problem, StringComparison.Ordinal);
        Assert.DoesNotContain(_rig.Web.Requests, static request => string.Equals(request.Uri.Host, "evil.example", StringComparison.Ordinal));
        Assert.True(GitHubStorage.Allowed(new Uri("https://pipelines.actions.githubusercontent.com/x")));
        Assert.False(GitHubStorage.Allowed(new Uri("https://productionresultssa7.blob.core.windows.net.evil.example/x")));
        Assert.False(GitHubStorage.Allowed(new Uri("http://productionresultssa7.blob.core.windows.net/x")));
    }

    [Fact]
    public async Task Waiting_for_checks_reads_again_at_growing_intervals_until_they_finish()
    {
        await _rig.ConnectAsync(GitHubWays.Device, "ghu_canary_wait");
        int reads = 0;
        _rig.Web.Serve(GitHubRig.Api("/repos/octo/hello/commits/abc/status"), _ => new(200, "{\"state\":\"pending\",\"statuses\":[]}", []));
        _rig.Web.Serve(GitHubRig.Api("/repos/octo/hello/commits/abc/check-runs?per_page=100"), _ => ++reads < 3
            ? new(200, "{\"total_count\":1,\"check_runs\":[{\"name\":\"build\",\"status\":\"in_progress\"}]}", [])
            : new(200, "{\"total_count\":1,\"check_runs\":[{\"name\":\"build\",\"status\":\"completed\",\"conclusion\":\"success\"}]}", []));

        Task<GitHubChecksWait> waiting = GitHubWaiting.WaitAsync(_rig.Parts.Client, "octo/hello", "abc", TimeSpan.FromMinutes(5), _rig.Time, Ct);
        while (!waiting.IsCompleted)
        {
            _rig.Time.Advance(TimeSpan.FromSeconds(1));
            await Task.Yield();
        }

        GitHubChecksWait waited = await waiting;
        Assert.True(waited.Settled);
        Assert.Equal(3, waited.Reads);
        Assert.InRange(waited.Waited, TimeSpan.FromSeconds(25), TimeSpan.FromSeconds(40));
    }

    [Fact]
    public async Task A_check_poll_and_late_repository_facts_cannot_follow_a_different_sign_in()
    {
        await _rig.ConnectAsync(GitHubWays.Device, "ghu_canary_wait");
        int original = _rig.Parts.Tokens.Account;
        GitHubKnown known = _rig.Parts.Known;
        known.Saw(original, "octo/hello", isPrivate: false);
        known.SawDefault(original, "octo/hello", "main");
        known.Installed(original, []);
        _rig.Web.Serve(GitHubRig.Api("/repos/octo/hello/commits/abc/status"), 200, """{"state":"pending","statuses":[]}""");
        _rig.Web.Serve(GitHubRig.Api("/repos/octo/hello/commits/abc/check-runs?per_page=100"), 200, """{"check_runs":[{"status":"in_progress"}]}""");
        Task<GitHubChecksWait> waiting = GitHubWaiting.WaitAsync(_rig.Parts.Client, "octo/hello", "abc", TimeSpan.FromMinutes(5), _rig.Time, Ct);
        Assert.False(waiting.IsCompleted);
        await _rig.Parts.Tokens.ForgetAsync(Ct);
        await _rig.ConnectAsync(GitHubWays.Token, "github_pat_canary_wait_next");
        _rig.Time.Advance(TimeSpan.FromMinutes(1));

        Ag1Exception refused = await Assert.ThrowsAsync<Ag1Exception>(() => waiting.WaitAsync(TimeSpan.FromSeconds(10), Ct));
        Assert.Equal(ErrorCodes.GitHubUnavailable, refused.Code);
        Assert.Equal(2, _rig.Sent.Count);
        Assert.Null(known.Private("octo/hello"));
        Assert.Null(known.DefaultBranch("octo/hello"));
        Assert.Null(known.Installations);

        known.Saw(_rig.Parts.Tokens.Account, "octo/hello", isPrivate: true);
        Assert.Throws<Ag1Exception>(() => known.Saw(original, "octo/hello", isPrivate: false));
        Assert.Throws<Ag1Exception>(() => known.SawDefault(original, "octo/hello", "other"));
        Assert.Throws<Ag1Exception>(() => known.Installed(original, []));
        Assert.True(known.Private("octo/hello"));
        Assert.Null(known.Installations);
        Assert.Null(known.DefaultBranch("octo/hello"));
    }

    [Fact]
    public async Task Changing_requests_are_a_second_apart()
    {
        DateTimeOffset start = _rig.Time.GetUtcNow();
        await _rig.Parts.Client.PaceAsync(Ct);
        Task second = _rig.Parts.Client.PaceAsync(Ct);

        Assert.False(second.IsCompleted);
        _rig.Time.Advance(GitHubClient.Spacing);
        await second;
        Assert.Equal(start + GitHubClient.Spacing, _rig.Time.GetUtcNow());
    }

    [Fact]
    public void The_token_goes_to_git_as_the_basic_password_of_x_access_token()
    {
        string header = ProviderEgress.Basic("x-access-token", "ghu_canary_basic");

        Assert.Equal(Convert.ToBase64String(Encoding.ASCII.GetBytes("x-access-token:ghu_canary_basic")), header);
        Assert.Equal(ErrorClass.Policy, ErrorCodes.GitHubPushRefused.Class);
    }

    [Fact]
    public void The_switches_are_kept_with_the_table_and_a_change_that_does_not_name_them_keeps_them()
    {
        using var folder = new Mcp.Catalog.Support.TestFolder();
        var store = new GitHubAccessStore(folder.Path, TimeProvider.System);
        Assert.Equal(new GitHubSwitchesBody(AskAfterOutside: true, CoAuthor: false, FullRightsSignIn: false), store.Body().Switches);

        store.Set(store.Body() with { Switches = new GitHubSwitchesBody(AskAfterOutside: false, CoAuthor: false, FullRightsSignIn: true) });
        store.Set(store.Body() with { Default = "read", Switches = null });

        GitHubAccessPolicy again = new GitHubAccessStore(folder.Path, TimeProvider.System).Policy;
        Assert.Equal((new GitHubSwitches(false, false, true), GitHubAccess.Read), (again.SwitchesOrDefault, again.Default));
    }

    [Fact]
    public void Commits_carry_the_accounts_no_reply_address_and_the_mcp_review_names_githubs_own_server_a_second_way_in()
    {
        var connection = new GitHubConnection("device", "octocat", null, [], null, null, null, null, null) { UserId = 583231 };

        Assert.Equal(("octocat", "583231+octocat@users.noreply.github.com"), connection.CommitIdentity);
        Assert.Equal("The Octocat", (connection with { Name = "The Octocat" }).CommitIdentity?.Name);
        Assert.Null((connection with { UserId = null }).CommitIdentity);
        Assert.Contains("second way in", ConnectionWiring.GitHubMcpNote("io.github.github/github-mcp-server", connected: true), StringComparison.Ordinal);
        Assert.Null(ConnectionWiring.GitHubMcpNote("io.github.github/github-mcp-server", connected: false));
        Assert.Null(ConnectionWiring.GitHubMcpNote("io.github.upstash/context7", connected: true));
    }
}
