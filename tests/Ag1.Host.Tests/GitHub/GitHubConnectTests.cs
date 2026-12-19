using Ag1.Contracts.Ipc;
using Ag1.Domain.Errors;
using Ag1.Host.GitHub;
using Ag1.Host.Tests.Mcp.Catalog.Support;

namespace Ag1.Host.Tests.GitHub;

/// <summary>
/// Connecting GitHub without pasting a token (the owner's request of 2026-12-03), against a stand-in GitHub CLI and a stand-in GitHub:
/// AG1 Sharp's own app by a one-time code when the build has its client id, its expiring token and refresh token kept; otherwise a CLI
/// signed in already gives its token at once, or its browser sign-in shows a code; every token is checked with GitHub before it is kept,
/// kept in the vault only, and disconnecting removes AG1 Sharp's copy alone and says where the grant is removed on GitHub.
/// </summary>
public sealed class GitHubConnectTests
{
    private const string Token = "gho_canary0123456789abcdef";
    private const string AppToken = "ghu_canary0123456789abcdef";
    private const string RefreshToken = "ghr_canary0123456789abcdef";
    private const string ClientId = "Iv23liTEST000000000";

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static GitHubRig CliRig(string? gh = GitHubRig.Gh)
    {
        var rig = new GitHubRig(clientId: null, gh);
        rig.Web.Serve(GitHubRig.Api("/user"), 200, "{\"login\":\"octocat\",\"name\":\"The Octocat\"}", ("X-OAuth-Scopes", "repo, read:org"));
        return rig;
    }

    private static GitHubRig AppRig(string deviceAnswer)
    {
        var rig = new GitHubRig(ClientId);
        rig.Web.Serve(GitHubRig.Api("/user"), 200, "{\"login\":\"octocat\",\"name\":\"The Octocat\"}");
        rig.Web.Serve("https://github.com/login/device/code", 200, "{\"device_code\":\"dc-secret\",\"user_code\":\"WDJB-MJHT\",\"verification_uri\":\"https://github.com/login/device\",\"expires_in\":900,\"interval\":5}");
        rig.Web.Serve("https://github.com/login/oauth/access_token", 200, deviceAnswer);
        return rig;
    }

    [Fact]
    public async Task A_github_cli_signed_in_already_gives_its_token_at_once_and_the_status_says_who_and_how()
    {
        using GitHubRig rig = CliRig();
        rig.Programs.Script = static started => started.Line.StartsWith("auth token", StringComparison.Ordinal) ? new FakePrograms.Run(0, Token + "\n", string.Empty) : new FakePrograms.Run(1, string.Empty, "unexpected");

        GitHubConnectBody connected = await rig.Parts.Connector.StartAsync(null, static _ => Task.FromResult(GitHubRig.Home), Ct);

        Assert.Equal((GitHubWays.Cli, "connected"), (connected.Way, connected.State));
        GitHubStatusBody status = connected.Status!;
        Assert.Equal(("Connected as octocat with the GitHub CLI", "octocat", "The Octocat"), (status.Summary, status.Login, status.Name));
        Assert.Equal(["repo", "read:org"], status.Scopes, StringComparer.Ordinal);
        Assert.Equal(("OAuth token of the GitHub CLI", GitHubWays.Cli, "the GitHub CLI", false), (status.TokenKind, status.Way, status.WayWords, status.Renews));
        Assert.StartsWith("Reaches every repository you can reach, private ones included", status.Permissions, StringComparison.Ordinal);
        Assert.Equal(Token, rig.Token);
        FakePrograms.Started asked = Assert.Single(rig.Programs.Starts);
        Assert.Equal((GitHubRig.Gh, "auth token --hostname github.com", GitHubRig.Home), (asked.Executable, asked.Line, asked.Workspace));
        Assert.Equal("1", asked.Variables["GH_PROMPT_DISABLED"]);
        Assert.Contains(GitHubChanges.Connected, rig.Changes, StringComparer.Ordinal);
        string kept = await File.ReadAllTextAsync(Path.Combine(rig.Folder.Path, "github.json"), Ct);
        Assert.DoesNotContain(Token, kept, StringComparison.Ordinal);
        Assert.Contains(GitHubRig.Home.ToString(), kept, StringComparison.Ordinal);
    }

    [Fact]
    public async Task The_clis_browser_sign_in_shows_its_code_waits_for_the_owner_then_takes_the_token()
    {
        using GitHubRig rig = CliRig();
        var approved = new TaskCompletionSource<int>(TaskCreationOptions.RunContinuationsAsynchronously);
        bool signedIn = false;
        rig.Programs.Script = started => started.Line switch
        {
            var line when line.StartsWith("auth token", StringComparison.Ordinal) => signedIn ? new FakePrograms.Run(0, Token, string.Empty) : new FakePrograms.Run(1, string.Empty, "no oauth token"),
            _ => new FakePrograms.Run(0, string.Empty, "! First copy your one-time code: 1A2B-3C4D\nOpen this URL to continue in your web browser: https://github.com/login/device\n") { Until = approved.Task },
        };
        GitHubConnector connector = rig.Parts.Connector;

        GitHubConnectBody shown = await connector.StartAsync(GitHubWays.Cli, static _ => Task.FromResult(GitHubRig.Home), Ct);
        GitHubConnectBody waiting = await connector.PollAsync(shown.FlowId, Ct);
        signedIn = true;
        approved.SetResult(0);
        GitHubConnectBody connected = await connector.PollAsync(shown.FlowId, Ct);

        Assert.Equal(("waiting", "1A2B-3C4D", "https://github.com/login/device"), (shown.State, shown.Code, shown.Page));
        Assert.Equal("waiting", waiting.State);
        Assert.Equal(("connected", "octocat"), (connected.State, connected.Status!.Login));
        Assert.Equal(["auth token --hostname github.com", "auth login --hostname github.com --git-protocol https --web --skip-ssh-key", "auth token --hostname github.com"], rig.Programs.Starts.Select(static start => start.Line), StringComparer.Ordinal);
        Assert.Equal(Token, rig.Token);
        await Assert.ThrowsAsync<Ag1Exception>(() => connector.PollAsync(shown.FlowId, Ct));
    }

    [Fact]
    public async Task A_sign_in_that_is_stopped_ends_the_cli_and_keeps_nothing()
    {
        using GitHubRig rig = CliRig();
        var never = new TaskCompletionSource<int>(TaskCreationOptions.RunContinuationsAsynchronously);
        FakePrograms.Run login = new(0, string.Empty, "! First copy your one-time code: 9Z8Y-7X6W\n") { Until = never.Task };
        rig.Programs.Script = started => started.Line.StartsWith("auth token", StringComparison.Ordinal) ? new FakePrograms.Run(1, string.Empty, string.Empty) : login;

        GitHubConnectBody shown = await rig.Parts.Connector.StartAsync(null, static _ => Task.FromResult(GitHubRig.Home), Ct);
        GitHubConnectBody stopped = await rig.Parts.Connector.CancelAsync(shown.FlowId);

        Assert.Equal(("cancelled", null), (stopped.State, stopped.Code));
        Assert.True(login.Ended.Task.IsCompleted);
        Assert.Empty(rig.Secrets.Values);
    }

    [Fact]
    public async Task Replacing_an_account_invalidates_the_previous_repository_page_without_waiting_for_expiry()
    {
        using GitHubRig rig = CliRig();
        await rig.ConnectAsync(GitHubWays.Token, AppToken);
        string repos = GitHubRig.Api("/user/repos?per_page=100&page=1&sort=pushed&affiliation=owner,collaborator,organization_member");
        rig.Web.Serve(repos, 200, """[{"full_name":"octocat/old","private":true}]""");
        rig.Web.Serve(GitHubRig.Api("/user/orgs?per_page=100"), 200, "[]");
        GitHubReposBody before = await rig.Parts.Methods.ReposAsync(new GitHubReposListBody(), Ct);
        Assert.Equal("octocat/old", Assert.Single(before.Repositories).FullName);
        rig.Web.Serve(GitHubRig.Api("/user"), 200, """{"login":"another"}""");
        await rig.Parts.Connector.KeepAsync(Token.ToCharArray(), GitHubWays.Token, Ct);
        rig.Web.Serve(repos, 200, """[{"full_name":"another/current"}]""");
        GitHubReposBody after = await rig.Parts.Methods.ReposAsync(new GitHubReposListBody(), Ct);
        Assert.Equal("another/current", Assert.Single(after.Repositories).FullName);
    }

    [Theory]
    [InlineData(401)]
    [InlineData(200)]
    public async Task A_rejected_replacement_preserves_the_working_account_and_both_tokens(int status)
    {
        using GitHubRig rig = CliRig();
        await rig.ConnectAsync(GitHubWays.Device, AppToken, RefreshToken);
        GitHubConnection? previous = rig.Parts.Store.Connection;
        rig.Web.Serve(GitHubRig.Api("/user"), status, "{\"message\":\"Bad credentials\"}");
        rig.Programs.Script = static _ => new FakePrograms.Run(0, Token, string.Empty);

        GitHubConnectBody failed = await rig.Parts.Connector.StartAsync(null, static _ => Task.FromResult(GitHubRig.Home), Ct);

        Assert.Equal("failed", failed.State);
        Assert.Same(previous, rig.Parts.Store.Connection);
        Assert.Equal((AppToken, RefreshToken), (rig.Token, rig.Refresh));
    }

    [Fact]
    public async Task A_token_github_does_not_accept_is_not_kept()
    {
        using GitHubRig rig = CliRig();
        rig.Web.Serve(GitHubRig.Api("/user"), 401, "{\"message\":\"Bad credentials\"}");
        rig.Programs.Script = static _ => new FakePrograms.Run(0, Token, string.Empty);

        GitHubConnectBody failed = await rig.Parts.Connector.StartAsync(null, static _ => Task.FromResult(GitHubRig.Home), Ct);

        Assert.Equal("failed", failed.State);
        Assert.Contains("Nothing was kept", failed.Message, StringComparison.Ordinal);
        Assert.Empty(rig.Secrets.Values);
    }

    [Fact]
    public async Task The_apps_device_sign_in_keeps_the_expiring_token_and_its_refresh_token_and_says_so_and_asks_no_more_often_than_github_says()
    {
        int asked = 0;
        using GitHubRig rig = AppRig("{}");
        rig.Web.Serve("https://github.com/login/oauth/access_token", _ => ++asked == 1
            ? new ScriptedWeb.Answer(200, "{\"error\":\"authorization_pending\"}", [])
            : new ScriptedWeb.Answer(200, "{\"access_token\":\"" + AppToken + "\",\"expires_in\":28800,\"refresh_token\":\"" + RefreshToken + "\",\"refresh_token_expires_in\":15811200,\"token_type\":\"bearer\",\"scope\":\"\"}", []));
        rig.Web.Serve(GitHubRig.Api("/user/installations?per_page=100"), 200, "{\"total_count\":1,\"installations\":[{\"id\":42,\"account\":{\"login\":\"octocat\",\"type\":\"User\"},\"repository_selection\":\"selected\",\"html_url\":\"https://github.com/settings/installations/42\",\"permissions\":{\"contents\":\"write\",\"issues\":\"write\",\"pull_requests\":\"write\",\"actions\":\"write\",\"checks\":\"read\",\"statuses\":\"read\",\"metadata\":\"read\"}}]}");
        rig.Web.Serve(GitHubRig.Api("/user/installations/42/repositories?per_page=100"), 200, "{\"total_count\":2,\"repositories\":[{\"full_name\":\"octocat/site\",\"private\":true},{\"full_name\":\"octocat/tools\",\"private\":false}]}");
        GitHubConnector connector = rig.Parts.Connector;

        GitHubStatusBody before = await connector.StatusAsync(check: false, Ct);
        GitHubConnectBody shown = await connector.StartAsync(null, static _ => throw new InvalidOperationException("no CLI"), Ct);
        GitHubConnectBody early = await connector.PollAsync(shown.FlowId, Ct);
        rig.Time.Advance(TimeSpan.FromSeconds(5));
        GitHubConnectBody pending = await connector.PollAsync(shown.FlowId, Ct);
        rig.Time.Advance(TimeSpan.FromSeconds(5));
        GitHubConnectBody connected = await connector.PollAsync(shown.FlowId, Ct);

        Assert.Equal((GitHubWays.Device, "Connect GitHub", true), (before.Ways[0].Id, before.Ways[0].Label, before.Ways[0].Available));
        Assert.Equal((GitHubWays.Device, "WDJB-MJHT", "https://github.com/login/device", 5), (shown.Way, shown.Code, shown.Page, shown.IntervalSeconds));
        Assert.Equal(("waiting", "waiting", "connected"), (early.State, pending.State, connected.State));
        Assert.Equal(2, asked);
        Assert.Equal("client_id=" + ClientId + "&scope=repo%20read%3Aorg", rig.SignIns[0]);
        Assert.Contains("grant_type=urn%3Aietf%3Aparams%3Aoauth%3Agrant-type%3Adevice_code", rig.SignIns[1], StringComparison.Ordinal);
        Assert.DoesNotContain(rig.SignIns, static body => body.Contains("secret", StringComparison.OrdinalIgnoreCase) && !body.Contains("dc-secret", StringComparison.Ordinal));
        Assert.All(rig.Web.Requests, static request => Assert.Single(request.Scope.Origins));
        Assert.Equal((AppToken, RefreshToken), (rig.Token, rig.Refresh));
        GitHubStatusBody status = connected.Status!;
        Assert.Equal(("Connected as octocat with AG1 Sharp's GitHub app", "AG1 Sharp's GitHub app", true), (status.Summary, status.WayWords, status.Renews));
        Assert.Equal(TestClockAt(TimeSpan.FromSeconds(10 + 15811200)), status.ExpiresAt);
        GitHubInstallationBody installation = Assert.Single(status.Installations!);
        Assert.Equal(("Your account: 2 repositories", "https://github.com/settings/installations/42", 2), (installation.Words, installation.ChangePage, installation.Repositories));
        Assert.Equal("In the repositories you chose: read and change code, issues, pull requests and workflow runs; read checks and commit statuses. It cannot change workflow files, settings or secrets.", status.Permissions);
        Assert.Equal(("Add an account or repositories on GitHub", "https://github.com/apps/ag1-sharp/installations/new"), (status.Links![0].Words, status.Links[0].Page));
        string kept = await File.ReadAllTextAsync(Path.Combine(rig.Folder.Path, "github.json"), Ct);
        Assert.DoesNotContain(AppToken, kept, StringComparison.Ordinal);
        Assert.DoesNotContain(RefreshToken, kept, StringComparison.Ordinal);
    }

    [Fact]
    public async Task An_app_authorised_but_installed_nowhere_says_so_and_links_the_install_page()
    {
        using GitHubRig rig = AppRig("{\"access_token\":\"" + AppToken + "\",\"expires_in\":28800,\"refresh_token\":\"" + RefreshToken + "\",\"refresh_token_expires_in\":15811200}");
        rig.Web.Serve(GitHubRig.Api("/user/installations?per_page=100"), 200, "{\"total_count\":0,\"installations\":[]}");
        GitHubConnectBody shown = await rig.Parts.Connector.StartAsync(GitHubWays.Device, static _ => throw new InvalidOperationException("no CLI"), Ct);
        rig.Time.Advance(TimeSpan.FromSeconds(5));
        GitHubStatusBody status = (await rig.Parts.Connector.PollAsync(shown.FlowId, Ct)).Status!;

        Assert.Empty(status.Installations!);
        Assert.Equal(("Install AG1 Sharp on your repositories", "https://github.com/apps/ag1-sharp/installations/new"), (status.Links![0].Words, status.Links[0].Page));
    }

    [Theory]
    [InlineData("{\"error\":\"expired_token\"}", "expired", "The code expired")]
    [InlineData("{\"error\":\"access_denied\"}", "failed", "cancelled on GitHub")]
    public async Task A_code_that_expired_or_was_denied_on_github_ends_the_sign_in_and_keeps_nothing(string answer, string state, string words)
    {
        using GitHubRig rig = AppRig(answer);
        GitHubConnectBody shown = await rig.Parts.Connector.StartAsync(null, static _ => throw new InvalidOperationException("no CLI"), Ct);
        rig.Time.Advance(TimeSpan.FromSeconds(5));

        GitHubConnectBody ended = await rig.Parts.Connector.PollAsync(shown.FlowId, Ct);

        Assert.Equal(state, ended.State);
        Assert.Contains(words, ended.Message, StringComparison.Ordinal);
        Assert.Empty(rig.Secrets.Values);
        await Assert.ThrowsAsync<Ag1Exception>(() => rig.Parts.Connector.PollAsync(shown.FlowId, Ct));
    }

    [Fact]
    public async Task A_code_not_approved_in_time_expires_without_asking_github_again()
    {
        using GitHubRig rig = AppRig("{\"error\":\"authorization_pending\"}");
        GitHubConnectBody shown = await rig.Parts.Connector.StartAsync(null, static _ => throw new InvalidOperationException("no CLI"), Ct);
        rig.Time.Advance(TimeSpan.FromSeconds(901));

        GitHubConnectBody expired = await rig.Parts.Connector.PollAsync(shown.FlowId, Ct);

        Assert.Equal("expired", expired.State);
        Assert.Single(rig.SignIns);
    }

    [Fact]
    public async Task Slow_down_makes_the_sign_in_ask_less_often_as_github_says()
    {
        int asked = 0;
        using GitHubRig rig = AppRig("{}");
        rig.Web.Serve("https://github.com/login/oauth/access_token", _ => ++asked == 1
            ? new ScriptedWeb.Answer(200, "{\"error\":\"slow_down\",\"interval\":10}", [])
            : new ScriptedWeb.Answer(200, "{\"error\":\"authorization_pending\"}", []));
        GitHubConnector connector = rig.Parts.Connector;
        GitHubConnectBody shown = await connector.StartAsync(null, static _ => throw new InvalidOperationException("no CLI"), Ct);
        rig.Time.Advance(TimeSpan.FromSeconds(5));

        GitHubConnectBody slowed = await connector.PollAsync(shown.FlowId, Ct);
        rig.Time.Advance(TimeSpan.FromSeconds(9));
        _ = await connector.PollAsync(shown.FlowId, Ct);
        int beforeTheInterval = asked;
        rig.Time.Advance(TimeSpan.FromSeconds(1));
        _ = await connector.PollAsync(shown.FlowId, Ct);

        Assert.Equal(("waiting", 10), (slowed.State, slowed.IntervalSeconds));
        Assert.Equal((1, 2), (beforeTheInterval, asked));
    }

    [Fact]
    public async Task With_no_app_in_the_build_and_no_cli_the_status_says_how_to_get_the_cli_in_plain_words_and_connecting_is_refused()
    {
        using GitHubRig rig = CliRig(gh: null);

        GitHubStatusBody status = await rig.Parts.Connector.StatusAsync(check: false, Ct);
        Ag1Exception refused = await Assert.ThrowsAsync<Ag1Exception>(() => rig.Parts.Connector.StartAsync(null, static _ => Task.FromResult(GitHubRig.Home), Ct));

        Assert.Equal((false, "Not connected"), (status.Connected, status.Summary));
        Assert.Equal([(GitHubWays.Device, false), (GitHubWays.Cli, false), (GitHubWays.Token, true)], status.Ways.Select(static way => (way.Id, way.Available)));
        Assert.Contains("winget install GitHub.cli", status.Ways[1].Detail, StringComparison.Ordinal);
        Assert.Equal(ErrorCodes.GitHubConnectFailed, refused.Code);
        Assert.Contains("cli.github.com", refused.Message, StringComparison.Ordinal);
        foreach (string words in status.Ways.Select(static way => way.Label + " " + way.Detail).Append(refused.Message))
        {
            Assert.DoesNotContain("client id", words, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain("device flow", words, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain("not set up", words, StringComparison.OrdinalIgnoreCase);
        }
    }

    [Fact]
    public async Task An_empty_client_id_in_github_json_turns_the_app_off_and_another_one_replaces_the_builds()
    {
        using GitHubRig rig = new(ClientId);
        await File.WriteAllTextAsync(Path.Combine(rig.Folder.Path, "github.json"), "{\"clientId\":\"\"}", Ct);
        using GitHubRig other = new(ClientId);
        await File.WriteAllTextAsync(Path.Combine(other.Folder.Path, "github.json"), "{\"clientId\":\"Iv1other\"}", Ct);

        Assert.Null(rig.Parts.Store.ClientId);
        Assert.Equal("Iv1other", other.Parts.Store.ClientId);
    }

    [Fact]
    public async Task Disconnecting_removes_ag1_sharps_copy_alone_and_says_where_the_grant_is_removed_on_github()
    {
        using GitHubRig rig = CliRig();
        rig.Programs.Script = static _ => new FakePrograms.Run(0, Token, string.Empty);
        _ = await rig.Parts.Connector.StartAsync(null, static _ => Task.FromResult(GitHubRig.Home), Ct);
        int started = rig.Programs.Starts.Count;

        GitHubStatusBody after = await rig.Parts.Connector.DisconnectAsync(Ct);

        Assert.False(after.Connected);
        Assert.Empty(rig.Secrets.Values);
        Assert.Equal(started, rig.Programs.Starts.Count);
        Assert.Contains(GitHubChanges.Disconnected, rig.Changes, StringComparer.Ordinal);
        Assert.Contains("gh auth logout", after.Next, StringComparison.Ordinal);
        Assert.Equal("https://github.com/settings/applications", Assert.Single(after.Links!).Page);
    }

    [Fact]
    public async Task Disconnecting_the_app_deletes_both_tokens_and_links_the_uninstall_and_revoke_pages()
    {
        using GitHubRig rig = new(ClientId);
        await rig.ConnectAsync(GitHubWays.Device, AppToken, RefreshToken, TimeSpan.FromHours(8), TimeSpan.FromDays(180));

        GitHubStatusBody after = await rig.Parts.Connector.DisconnectAsync(Ct);

        Assert.Empty(rig.Secrets.Values);
        Assert.Contains("stays installed and authorised", after.Next, StringComparison.Ordinal);
        Assert.Equal(["https://github.com/settings/installations", "https://github.com/settings/apps/authorizations"], after.Links!.Select(static link => link.Page), StringComparer.Ordinal);
    }

    private static string TestClockAt(TimeSpan after) => (Ag1.Testing.TestClock.Start + after).ToString("O", System.Globalization.CultureInfo.InvariantCulture);
}
