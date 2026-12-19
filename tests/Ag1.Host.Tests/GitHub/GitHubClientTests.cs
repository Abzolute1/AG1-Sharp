using System.Globalization;
using Ag1.Contracts.Ipc;
using Ag1.Domain.Errors;
using Ag1.Domain.GitHub;
using Ag1.Host.GitHub;
using Ag1.Host.Tests.Mcp.Catalog.Support;
using Ag1.Testing;

namespace Ag1.Host.Tests.GitHub;

/// <summary>
/// The Host's one sender to GitHub (2026-12-03): only the endpoints on its list for the request's class, refused before anything leaves;
/// every refusal GitHub gives said in plain words with the next step, from canned answers; rate limits obeyed, every request held until
/// they end and backing off further each time, never hammering; a page read again asked with <c>If-None-Match</c>.
/// </summary>
public sealed class GitHubClientTests
{
    private const string Repo = "/repos/acme/site";

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static async Task<GitHubRig> RigAsync(string way = GitHubWays.Device)
    {
        var rig = new GitHubRig("Iv23liTEST000000000");
        await rig.ConnectAsync(way, string.Equals(way, GitHubWays.Token, StringComparison.Ordinal) ? "github_pat_0123456789" : "ghu_0123456789abcdef", string.Equals(way, GitHubWays.Device, StringComparison.Ordinal) ? "ghr_0123456789abcdef" : null, TimeSpan.FromHours(8), TimeSpan.FromDays(180));
        return rig;
    }

    private static Task<GitHubAnswer> GetAsync(GitHubRig rig, string path = Repo + "/issues/7", string? repository = "acme/site") =>
        rig.Parts.Client.SendAsync("GET", path, "application/vnd.github+json", body: null, GitHubActionClass.Read, repository, Ct);

    [Theory]
    [InlineData("DELETE", "/repos/acme/site/git/refs/heads/main", GitHubActionClass.Push)]
    [InlineData("DELETE", "/repos/acme/site", GitHubActionClass.Read)]
    [InlineData("POST", "/user/repos", GitHubActionClass.Read)]
    [InlineData("POST", "/gists", GitHubActionClass.Comment)]
    [InlineData("PATCH", "/repos/acme/site", GitHubActionClass.PullRequest)]
    [InlineData("PUT", "/repos/acme/site/collaborators/mallory", GitHubActionClass.Comment)]
    [InlineData("GET", "/repos/acme/site/actions/secrets", GitHubActionClass.Read)]
    [InlineData("PUT", "/repos/acme/site/actions/secrets/TOKEN", GitHubActionClass.Workflows)]
    [InlineData("POST", "/repos/acme/site/hooks", GitHubActionClass.Comment)]
    [InlineData("POST", "/repos/acme/site/keys", GitHubActionClass.Comment)]
    [InlineData("DELETE", "/repos/acme/site/git/refs/tags/v1", GitHubActionClass.ForcePush)]
    [InlineData("POST", "/repos/acme/site/issues/7/comments", GitHubActionClass.Merge)]
    [InlineData("PUT", "/repos/acme/site/pulls/7/merge", GitHubActionClass.PullRequest)]
    [InlineData("POST", "/repos/acme/site/issues/7/comments", GitHubActionClass.Read)]
    [InlineData("GET", "/repos/acme/site/../../user", GitHubActionClass.Read)]
    public async Task A_request_outside_the_list_for_its_class_is_refused_before_anything_leaves(string method, string path, GitHubActionClass actionClass)
    {
        using GitHubRig rig = await RigAsync();

        Ag1Exception refused = await Assert.ThrowsAsync<Ag1Exception>(() => rig.Parts.Client.SendAsync(method, path, "application/vnd.github+json", string.Equals(method, "GET", StringComparison.Ordinal) ? null : "{}"u8.ToArray(), actionClass, "acme/site", Ct));

        Assert.Equal(ErrorCodes.GitHubEndpointRefused, refused.Code);
        Assert.Contains("never makes this request", refused.Message, StringComparison.Ordinal);
        Assert.Contains("nothing was sent", refused.Message, StringComparison.Ordinal);
        Assert.Empty(rig.Web.Requests);
    }

    [Theory]
    [InlineData("GET", "/repos/acme/site/commits/main/status", GitHubActionClass.Read)]
    [InlineData("GET", "/repos/acme/site/actions/runs?branch=main&per_page=30", GitHubActionClass.Read)]
    [InlineData("GET", "/repos/acme/site/contents/src/deep/file.cs?ref=v1", GitHubActionClass.Read)]
    [InlineData("POST", "/repos/acme/site/issues", GitHubActionClass.Comment)]
    [InlineData("POST", "/repos/acme/site/pulls", GitHubActionClass.PullRequest)]
    [InlineData("PATCH", "/repos/acme/site/pulls/7", GitHubActionClass.Merge)]
    [InlineData("PUT", "/repos/acme/site/pulls/7/merge", GitHubActionClass.Merge)]
    [InlineData("POST", "/repos/acme/site/actions/runs/9/rerun-failed-jobs", GitHubActionClass.Workflows)]
    public void An_endpoint_on_the_list_passes_for_its_class(string method, string path, GitHubActionClass actionClass) =>
        GitHubEndpoints.Check(method, path, actionClass);

    [Fact]
    public void Nothing_on_the_list_deletes_or_changes_settings_secrets_keys_hooks_collaborators_or_visibility()
    {
        Assert.DoesNotContain(GitHubEndpoints.All, static endpoint => string.Equals(endpoint.Method, "DELETE", StringComparison.Ordinal));
        Assert.DoesNotContain(GitHubEndpoints.All, static endpoint => !string.Equals(endpoint.Method, "GET", StringComparison.Ordinal) && endpoint.Template.StartsWith("/user", StringComparison.Ordinal));
        string[] never = ["secrets", "keys", "hooks", "collaborators", "settings", "gists", "invitations", "environments", "rulesets", "branches", "workflows/{id}/enable"];
        Assert.DoesNotContain(GitHubEndpoints.All, endpoint => never.Any(word => endpoint.Template.Contains(word, StringComparison.Ordinal)));
        Assert.DoesNotContain(GitHubEndpoints.All, static endpoint => string.Equals(endpoint.Method, "PATCH", StringComparison.Ordinal) && string.Equals(endpoint.Template, "/repos/{owner}/{repo}", StringComparison.Ordinal));
    }

    [Theory]
    [InlineData(GitHubWays.Device, 401, "{\"message\":\"Bad credentials\"}", "", "Connect GitHub again in Settings, GitHub.")]
    [InlineData(GitHubWays.Token, 401, "{\"message\":\"Bad credentials\"}", "", "Make a new one on GitHub and paste it in Settings, GitHub.")]
    [InlineData(GitHubWays.Device, 403, "{\"message\":\"Resource protected by organization SAML enforcement.\"}", "required; url=https://github.com/orgs/acme/sso?authorization_request=abc", "The organisation acme uses single sign-on, and you need to authorise AG1 Sharp for it. Open https://github.com/orgs/acme/sso?authorization_request=abc, then try again.")]
    [InlineData(GitHubWays.Cli, 403, "{\"message\":\"Although you appear to have the correct authorization credentials, the `acme` organization has enabled OAuth App access restrictions.\"}", "", "The organisation acme must approve this app before it can reach its repositories.")]
    [InlineData(GitHubWays.Device, 403, "{\"message\":\"Resource not accessible by integration\"}", "", "AG1 Sharp's GitHub app may not do this in acme/site")]
    [InlineData(GitHubWays.Token, 403, "{\"message\":\"Resource not accessible by personal access token\"}", "", "The token you pasted does not allow this in acme/site.")]
    [InlineData(GitHubWays.Device, 422, "{\"message\":\"refusing to allow a GitHub App to create or update workflow `.github/workflows/ci.yml` without `workflows` permission\"}", "", "GitHub refuses changes to workflow files (.github/workflows) from AG1 Sharp")]
    public async Task Each_refusal_is_said_in_plain_words_with_the_next_step(string way, int status, string body, string sso, string words)
    {
        using GitHubRig rig = await RigAsync(way);
        rig.Web.Serve("https://github.com/login/oauth/access_token", 200, "{\"error\":\"incorrect_client_credentials\"}");
        (string, string)[] headers = sso.Length == 0 ? [] : [("X-GitHub-SSO", sso)];
        rig.Web.Serve(GitHubRig.Api(Repo + "/issues/7"), status, body, headers);

        GitHubAnswer answer = await GetAsync(rig);

        Assert.Equal(status, answer.Status);
        Assert.Contains(words, answer.Problem, StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_repository_on_an_account_the_app_is_not_installed_on_or_not_given_to_it_says_where_to_add_it()
    {
        using GitHubRig rig = await RigAsync();
        rig.Web.Serve(GitHubRig.Api(Repo + "/issues/7"), 404, "{\"message\":\"Not Found\"}");
        rig.Web.Serve(GitHubRig.Api("/repos/octocat/other/issues/7"), 404, "{\"message\":\"Not Found\"}");
        rig.Parts.Known.Installed(rig.Parts.Tokens.Account, [new GitHubInstallation(42, "octocat", false, false, ["octocat/site"], "https://github.com/settings/installations/42", new Dictionary<string, string>(StringComparer.Ordinal))]);

        GitHubAnswer notInstalled = await GetAsync(rig);
        GitHubAnswer notGiven = await GetAsync(rig, "/repos/octocat/other/issues/7", "octocat/other");

        Assert.Equal("AG1 Sharp's GitHub app is not installed on acme, so it cannot reach acme/site. Install it there: https://github.com/apps/ag1-sharp/installations/new (in an organisation, an owner may have to approve it).", notInstalled.Problem);
        Assert.Equal("AG1 Sharp's GitHub app was not given octocat/other. Add it on GitHub: https://github.com/settings/installations/42", notGiven.Problem);
    }

    [Fact]
    public async Task The_hourly_limit_holds_every_request_until_it_resets_says_when_and_sends_nothing_meanwhile()
    {
        using GitHubRig rig = await RigAsync();
        DateTimeOffset reset = TestClock.Start.AddMinutes(37);
        string resetAt = reset.ToUnixTimeSeconds().ToString(CultureInfo.InvariantCulture);
        int sent = 0;
        rig.Web.Serve(GitHubRig.Api(Repo + "/issues/7"), _ => ++sent == 1
            ? new ScriptedWeb.Answer(403, "{\"message\":\"API rate limit exceeded for user ID 1.\"}", [("x-ratelimit-remaining", "0"), ("x-ratelimit-reset", resetAt)])
            : new ScriptedWeb.Answer(200, "{}", []));

        GitHubAnswer limited = await GetAsync(rig);
        Ag1Exception held = await Assert.ThrowsAsync<Ag1Exception>(() => GetAsync(rig));
        rig.Time.Advance(TimeSpan.FromMinutes(37));
        GitHubAnswer resumed = await GetAsync(rig);

        Assert.Equal(GitHubFailures.HourlyLimit(reset), limited.Problem);
        Assert.Contains("It resumes at 00:37 UTC", limited.Problem, StringComparison.Ordinal);
        Assert.Equal((ErrorCodes.GitHubLimited, limited.Problem), (held.Code, held.Message));
        Assert.Equal(200, resumed.Status);
        Assert.Equal(2, sent);
    }

    [Fact]
    public async Task A_secondary_limit_obeys_retry_after_and_backs_off_further_each_time()
    {
        using GitHubRig rig = await RigAsync();
        rig.Web.Serve(GitHubRig.Api(Repo + "/issues/7"), 403, "{\"message\":\"You have exceeded a secondary rate limit. Please wait a few minutes before you try again.\"}", ("retry-after", "60"));

        GitHubAnswer first = await GetAsync(rig);
        rig.Time.Advance(TimeSpan.FromSeconds(59));
        await Assert.ThrowsAsync<Ag1Exception>(() => GetAsync(rig));
        rig.Time.Advance(TimeSpan.FromSeconds(1));
        GitHubAnswer second = await GetAsync(rig);

        Assert.Equal(GitHubFailures.SlowDown(TestClock.Start.AddSeconds(60)), first.Problem);
        Assert.Equal(GitHubFailures.SlowDown(TestClock.Start.AddSeconds(60 + 120)), second.Problem);
        Assert.Equal(2, rig.Sent.Count);
    }

    [Fact]
    public async Task A_429_with_no_time_waits_a_minute_then_longer_up_to_a_quarter_of_an_hour()
    {
        using GitHubRig rig = await RigAsync();
        rig.Web.Serve(GitHubRig.Api(Repo + "/issues/7"), 429, "{\"message\":\"Too many requests\"}");
        var waits = new List<int>();
        int held = 0;

        // Each send that gets through is answered 429 again, which holds the next one longer.
        _ = await GetAsync(rig);
        for (int attempt = 0; attempt < 5; attempt++)
        {
            int minutes = 0;
            while (true)
            {
                try
                {
                    _ = await GetAsync(rig);
                    break;
                }
                catch (Ag1Exception refused) when (refused.Code == ErrorCodes.GitHubLimited)
                {
                    held++;
                    rig.Time.Advance(TimeSpan.FromMinutes(1));
                    minutes++;
                }
            }

            waits.Add(minutes);
        }

        Assert.Equal([1, 2, 4, 8, 15], waits);
        Assert.Equal(6, rig.Sent.Count);
        Assert.Equal(30, held);
    }

    [Fact]
    public async Task A_page_read_again_asks_if_it_changed_and_a_304_answers_what_was_kept()
    {
        using GitHubRig rig = await RigAsync();
        rig.Web.Serve(GitHubRig.Api(Repo + "/issues/7"), request => string.Equals(ScriptedWeb.HeaderOf(request, "If-None-Match"), "\"v1\"", StringComparison.Ordinal)
            ? new ScriptedWeb.Answer(304, string.Empty, [])
            : new ScriptedWeb.Answer(200, "{\"number\":7}", [("ETag", "\"v1\"")]));

        GitHubAnswer first = await GetAsync(rig);
        GitHubAnswer again = await GetAsync(rig);

        Assert.Equal((200, false), (first.Status, first.FromKept));
        Assert.Equal((200, true, "{\"number\":7}"), (again.Status, again.FromKept, System.Text.Encoding.UTF8.GetString(again.Body)));
        Assert.Null(ScriptedWeb.HeaderOf(rig.Web.Requests[0], "If-None-Match"));
        Assert.Equal("\"v1\"", ScriptedWeb.HeaderOf(rig.Web.Requests[1], "If-None-Match"));
    }

    [Fact]
    public async Task A_late_304_cannot_hand_back_the_old_accounts_page_after_sign_out()
    {
        using GitHubRig rig = await RigAsync();
        string url = GitHubRig.Api(Repo + "/issues/7");
        rig.Web.Serve(url, 200, "{\"number\":7}", ("ETag", "\"v1\""));
        _ = await GetAsync(rig);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        rig.Web.Held = release.Task;
        rig.Web.Serve(url, 304, string.Empty);
        Task<GitHubAnswer> pending = rig.Parts.Client.SendAsync("GET", Repo + "/issues/7", "application/vnd.github+json",
            body: null, GitHubActionClass.Read, "acme/site", Ct);
        Assert.False(pending.IsCompleted);
        await rig.Parts.Tokens.ForgetAsync(Ct);
        release.SetResult();
        Ag1Exception refused = await Assert.ThrowsAsync<Ag1Exception>(() => pending);
        Assert.Equal(ErrorCodes.GitHubUnavailable, refused.Code);
        Assert.Equal("\"v1\"", ScriptedWeb.HeaderOf(rig.Web.Requests[^1], "If-None-Match"));
    }

    [Fact]
    public async Task An_issue_waiting_for_its_time_slot_is_not_posted_as_the_next_user()
    {
        using GitHubRig rig = await RigAsync();
        GitHubClient client = rig.Parts.Client;
        await client.PaceAsync(Ct);
        Task<GitHubAnswer> queued = client.SendAsync("POST", Repo + "/issues", GitHubRequest.Json,
            "{\"title\":\"test\"}"u8.ToArray(), GitHubActionClass.Comment, "acme/site", Ct);
        Assert.False(queued.IsCompleted);
        await rig.Parts.Tokens.ForgetAsync(Ct);
        await rig.ConnectAsync(GitHubWays.Token, "github_pat_next-account-fixture");
        rig.Time.Advance(GitHubClient.Spacing);

        Ag1Exception refused = await Assert.ThrowsAsync<Ag1Exception>(() => queued.WaitAsync(TimeSpan.FromSeconds(10), Ct));
        Assert.Equal(ErrorCodes.GitHubUnavailable, refused.Code);
        Assert.Empty(rig.Web.Requests);
        Assert.Null(rig.Parts.Store.Connection!.Problem);
    }

    [Theory]
    [InlineData("9223372036854775807")]
    [InlineData("-9223372036854775808")]
    [InlineData("wrong")]
    public async Task An_impossible_rate_limit_timestamp_still_backs_off_and_recovers(string reset)
    {
        using GitHubRig rig = await RigAsync();
        string url = GitHubRig.Api(Repo + "/issues/7");
        rig.Web.Serve(url, 403, "{}", ("x-ratelimit-remaining", "0"), ("x-ratelimit-reset", reset));
        GitHubAnswer first = await GetAsync(rig);
        Assert.NotNull(first.Problem);
        Ag1Exception held = await Assert.ThrowsAsync<Ag1Exception>(() => GetAsync(rig));
        Assert.Equal(ErrorCodes.GitHubLimited, held.Code);
        rig.Time.Advance(TimeSpan.FromMinutes(1));
        rig.Web.Serve(url, 200, "{}");
        Assert.Equal(200, (await GetAsync(rig)).Status);
        Assert.Equal(2, rig.Web.Requests.Count);
    }
}
