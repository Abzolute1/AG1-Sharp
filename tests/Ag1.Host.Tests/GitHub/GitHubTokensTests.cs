using Ag1.Contracts.Ipc;
using Ag1.Domain.GitHub;
using Ag1.Domain.Secrets;
using Ag1.Host.GitHub;
using Ag1.Host.Tests.Mcp.Catalog.Support;

namespace Ag1.Host.Tests.GitHub;

/// <summary>
/// AG1 Sharp's GitHub tokens (2026-12-03): the app's eight-hour token renewed before it ends and when GitHub refuses it, one renewal at a
/// time since a refresh makes GitHub drop the old pair; the GitHub CLI's token read again when GitHub refuses the kept copy; a sign-in
/// whose refresh token ended says so plainly; a token the owner pasted since is never overwritten. Every answer is canned.
/// </summary>
public sealed class GitHubTokensTests
{
    private const string ClientId = "Iv23liTEST000000000";
    private const string Access = "ghu_old0123456789abcdef";
    private const string Refresh = "ghr_old0123456789abcdef";
    private const string NewAccess = "ghu_new0123456789abcdef";
    private const string NewRefresh = "ghr_new0123456789abcdef";
    private const string Refreshed = "{\"access_token\":\"" + NewAccess + "\",\"expires_in\":28800,\"refresh_token\":\"" + NewRefresh + "\",\"refresh_token_expires_in\":15811200,\"token_type\":\"bearer\"}";
    private const string RefreshPage = "https://github.com/login/oauth/access_token";

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static async Task<GitHubRig> AppAsync(TimeSpan? accessLasts = null, TimeSpan? refreshLasts = null)
    {
        var rig = new GitHubRig(ClientId);
        await rig.ConnectAsync(GitHubWays.Device, Access, Refresh, accessLasts ?? TimeSpan.FromHours(8), refreshLasts ?? TimeSpan.FromDays(180));
        return rig;
    }

    private static Task<GitHubAnswer> ReadAsync(GitHubRig rig) =>
        rig.Parts.Client.SendAsync("GET", "/repos/octo/hello", "application/vnd.github+json", body: null, GitHubActionClass.Read, "octo/hello", Ct);

    [Theory]
    [InlineData("github")]
    [InlineData("github-refresh")]
    [InlineData("metadata")]
    public async Task An_incomplete_sign_in_keeps_the_old_local_pair_and_identity(string failure)
    {
        using GitHubRig rig = await AppAsync();
        GitHubTokens tokens = rig.Parts.Tokens;
        GitHubConnection old = Assert.IsType<GitHubConnection>(rig.Parts.Store.Connection);
        int seen = tokens.Generation;
        int account = tokens.Account;
        if (string.Equals(failure, "metadata", StringComparison.Ordinal))
        {
            Directory.CreateDirectory(Path.Combine(rig.Folder.Path, "github.json.partial"));
        }
        else
        {
            rig.Secrets.LoseNextWriteFor = failure;
        }

        Exception? error = await Record.ExceptionAsync(() => tokens.CommitAsync(seen, null, old with { TokenDigest = GitHubTokens.Digest(NewAccess) }, NewAccess.ToCharArray(), NewRefresh.ToCharArray(), Ct));
        Assert.True(error is IOException or UnauthorizedAccessException);
        Assert.Equal(Access, rig.Token);
        Assert.Equal(Refresh, rig.Refresh);
        Assert.Same(old, rig.Parts.Store.Connection);
        Assert.Equal(old.TokenDigest, new GitHubConnectionStore(rig.Folder.Path, ClientId).Connection?.TokenDigest);
        Assert.Equal((seen, account), (tokens.Generation, tokens.Account));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Every_durable_write_is_safe_to_restart_including_the_writes_of_a_rollback(bool rollBack)
    {
        using GitHubRig rig = await AppAsync();
        GitHubTokens tokens = rig.Parts.Tokens;
        GitHubConnection old = Assert.IsType<GitHubConnection>(rig.Parts.Store.Connection);
        var cuts = new List<(string? Token, string? Refresh, byte[] Metadata)>();
        string path = Path.Combine(rig.Folder.Path, "github.json");
        rig.Secrets.AfterWrite = () => cuts.Add((rig.Token, rig.Refresh, File.ReadAllBytes(path)));
        if (rollBack)
        {
            Directory.CreateDirectory(path + ".partial");
        }

        Exception? error = await Record.ExceptionAsync(() => tokens.CommitAsync(tokens.Generation, null, old with { Login = "other" }, NewAccess.ToCharArray(), NewRefresh.ToCharArray(), Ct));
        Assert.Equal(rollBack, error is IOException or UnauthorizedAccessException);
        Assert.Equal(rollBack ? 6 : 3, cuts.Count);
        foreach ((string? token, string? refresh, byte[] metadata) in cuts)
        {
            Assert.True(refresh is null || (token, refresh) is (Access, Refresh) or (NewAccess, NewRefresh));
            await AssertRestartAsync(token, refresh, metadata);
        }

        GitHubConnection after = Assert.IsType<GitHubConnection>(new GitHubConnectionStore(rig.Folder.Path, ClientId).Connection);
        Assert.Equal(rollBack ? old.Login : "other", after.Login);
        Assert.Equal(GitHubTokens.Digest(rollBack ? Access : NewAccess), after.TokenDigest);
        Assert.Equal(rollBack ? old.RefreshDigest : GitHubTokens.Digest(NewRefresh), after.RefreshDigest);
    }

    private static async Task AssertRestartAsync(string? token, string? refresh, byte[] metadata)
    {
        using var restart = new GitHubRig(ClientId);
        await File.WriteAllBytesAsync(Path.Combine(restart.Folder.Path, "github.json"), metadata, Ct);
        using var kept = new SecretValue(Assert.IsType<string>(token));
        _ = await restart.Secrets.SetAsync(SecretNames.ProviderKind, GitHubApi.SecretRef, kept, Ct);
        if (refresh is not null)
        {
            using var renewal = new SecretValue(refresh);
            _ = await restart.Secrets.SetAsync(SecretNames.ProviderKind, GitHubTokens.RefreshRef, renewal, Ct);
        }

        restart.Web.Serve(RefreshPage, 200, Refreshed);
        bool canRenew = (token, refresh) == (Access, Refresh);
        Assert.Equal(canRenew, await restart.Parts.Tokens.RenewAsync(0, Ct));
        Assert.Equal(canRenew ? 1 : 0, restart.SignIns.Count);
    }

    [Fact]
    public async Task A_changed_refresh_value_is_never_sent_after_a_restart()
    {
        using GitHubRig rig = await AppAsync();
        GitHubConnection old = Assert.IsType<GitHubConnection>(rig.Parts.Store.Connection);
        Assert.True(await rig.Parts.Tokens.CommitAsync(0, null, old, NewAccess.ToCharArray(), NewRefresh.ToCharArray(), Ct));
        using var replacement = new SecretValue(Refresh);
        _ = await rig.Secrets.SetAsync(SecretNames.ProviderKind, GitHubTokens.RefreshRef, replacement, Ct);
        var restart = new GitHubParts(rig.Folder.Path, rig.Web, rig.Secrets, rig.Secrets, rig.Programs, static _ => null, rig.Time, ClientId);

        Assert.False(await restart.Tokens.RenewAsync(0, Ct));
        Assert.Empty(rig.SignIns);
        Assert.NotNull(restart.Store.Connection?.Problem);
        Assert.Equal(NewAccess, rig.Token);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Disconnect_wins_over_a_late_refresh(bool success)
    {
        using GitHubRig rig = await AppAsync();
        using var entered = new ManualResetEventSlim();
        using var release = new ManualResetEventSlim();
        rig.Web.Serve(RefreshPage, _ =>
        {
            entered.Set();
            release.Wait(TimeSpan.FromSeconds(30));
            return new ScriptedWeb.Answer(200, success ? Refreshed : "{}", []);
        });

        Task<bool> renewing = rig.Parts.Tokens.RenewAsync(rig.Parts.Tokens.Generation, Ct);
        try
        {
            Assert.True(entered.Wait(TimeSpan.FromSeconds(30), Ct));
            _ = await rig.Parts.Connector.DisconnectAsync(Ct);
        }
        finally
        {
            release.Set();
        }

        Assert.False(await renewing);
        Assert.Null(rig.Token);
        Assert.Null(rig.Refresh);
        Assert.Null(rig.Parts.Store.Connection);
    }

    [Fact]
    public async Task Two_renewals_at_once_make_one_refresh_and_both_take_its_tokens()
    {
        using GitHubRig rig = await AppAsync();
        using var entered = new ManualResetEventSlim();
        using var release = new ManualResetEventSlim();
        var forms = new List<string>();
        rig.Web.Serve(RefreshPage, request =>
        {
            // The form is read here: it is zeroed once sent, so that the refresh token does not stay in memory.
            forms.Add(ScriptedWeb.BodyOf(request));
            entered.Set();
            release.Wait(TimeSpan.FromSeconds(30));
            return new ScriptedWeb.Answer(200, Refreshed, []);
        });
        int seen = rig.Parts.Tokens.Generation;

        Task<bool> first = rig.Parts.Tokens.RenewAsync(seen, Ct);
        Assert.True(entered.Wait(TimeSpan.FromSeconds(30), Ct));
        Task<bool> second = rig.Parts.Tokens.RenewAsync(seen, Ct);
        release.Set();
        bool[] renewed = await Task.WhenAll(first, second);

        Assert.Equal([true, true], renewed);
        string form = Assert.Single(forms);
        Assert.Equal("client_id=" + ClientId + "&grant_type=refresh_token&refresh_token=" + Refresh, form);
        Assert.DoesNotContain(Refresh, Assert.Single(rig.SignIns), StringComparison.Ordinal);
        Assert.Equal((NewAccess, NewRefresh), (rig.Token, rig.Refresh));
        Assert.Null(rig.Parts.Store.Connection!.Problem);
        Assert.Equal(GitHubTokens.Digest(NewAccess), rig.Parts.Store.Connection.TokenDigest);
    }

    [Fact]
    public async Task A_renewal_asked_for_a_token_that_was_renewed_meanwhile_sends_nothing()
    {
        using GitHubRig rig = await AppAsync();
        rig.Web.Serve(RefreshPage, 200, Refreshed);
        int seen = rig.Parts.Tokens.Generation;
        Assert.True(await rig.Parts.Tokens.RenewAsync(seen, Ct));

        bool again = await rig.Parts.Tokens.RenewAsync(seen, Ct);

        Assert.True(again);
        Assert.Single(rig.SignIns);
    }

    [Fact]
    public async Task A_401_renews_the_token_once_and_sends_again()
    {
        using GitHubRig rig = await AppAsync();
        rig.Web.Serve(RefreshPage, 200, Refreshed);
        int reads = 0;
        rig.Web.Serve(GitHubRig.Api("/repos/octo/hello"), _ => ++reads == 1
            ? new ScriptedWeb.Answer(401, "{\"message\":\"Bad credentials\"}", [])
            : new ScriptedWeb.Answer(200, "{\"full_name\":\"octo/hello\",\"private\":false}", []));

        GitHubAnswer answer = await ReadAsync(rig);

        Assert.Equal(200, answer.Status);
        Assert.Equal(["GET /repos/octo/hello", "GET /repos/octo/hello"], rig.Sent, StringComparer.Ordinal);
        Assert.Single(rig.SignIns);
        Assert.Equal(NewAccess, rig.Token);
    }

    [Fact]
    public async Task A_token_about_to_end_is_renewed_before_the_request()
    {
        using GitHubRig rig = await AppAsync(accessLasts: TimeSpan.FromMinutes(4));
        rig.Web.Serve(RefreshPage, 200, Refreshed);
        rig.Web.Serve(GitHubRig.Api("/repos/octo/hello"), 200, "{}");

        _ = await ReadAsync(rig);

        Assert.Single(rig.SignIns);
        Assert.Equal(["GET /repos/octo/hello"], rig.Sent, StringComparer.Ordinal);
        Assert.Equal(NewAccess, rig.Token);
    }

    [Fact]
    public async Task A_sign_in_whose_six_months_ended_says_so_and_sends_no_refresh()
    {
        using GitHubRig rig = await AppAsync(refreshLasts: TimeSpan.FromMinutes(1));
        rig.Time.Advance(TimeSpan.FromMinutes(2));
        rig.Web.Serve(GitHubRig.Api("/repos/octo/hello"), 401, "{\"message\":\"Bad credentials\"}");

        GitHubAnswer answer = await ReadAsync(rig);

        Assert.Empty(rig.SignIns);
        Assert.Equal(GitHubFailures.Ended, answer.Problem);
        Assert.Equal(GitHubFailures.Ended, rig.Parts.Store.Connection!.Problem);
        Assert.Contains(GitHubChanges.Connected, rig.Changes, StringComparer.Ordinal);
        GitHubStatusBody status = await rig.Parts.Connector.StatusAsync(check: false, Ct);
        Assert.Equal(GitHubFailures.Ended, status.Problem);
    }

    [Fact]
    public async Task A_refresh_token_github_no_longer_takes_ends_the_sign_in_in_plain_words()
    {
        using GitHubRig rig = await AppAsync();
        rig.Web.Serve(RefreshPage, 200, "{\"error\":\"bad_refresh_token\",\"error_description\":\"The refresh token passed is incorrect or expired.\"}");
        rig.Web.Serve(GitHubRig.Api("/repos/octo/hello"), 401, "{\"message\":\"Bad credentials\"}");

        GitHubAnswer answer = await ReadAsync(rig);

        Assert.Equal(401, answer.Status);
        Assert.Equal(GitHubFailures.Ended, answer.Problem);
        Assert.Equal((Access, Refresh), (rig.Token, rig.Refresh));
        Assert.Single(rig.Sent);
    }

    [Fact]
    public async Task A_token_the_owner_pasted_since_is_never_refreshed_over()
    {
        using GitHubRig rig = await AppAsync();
        const string Pasted = "github_pat_pasted0123456789";
        using (var value = new Ag1.Domain.Secrets.SecretValue(Pasted))
        {
            _ = await rig.Secrets.SetAsync(Ag1.Domain.Secrets.SecretNames.ProviderKind, GitHubApi.SecretRef, value, Ct);
        }

        rig.Web.Serve(RefreshPage, 200, Refreshed);

        bool renewed = await rig.Parts.Tokens.RenewAsync(rig.Parts.Tokens.Generation, Ct);

        Assert.False(renewed);
        Assert.Empty(rig.SignIns);
        Assert.Equal(Pasted, rig.Token);
    }

    [Fact]
    public async Task A_manually_replaced_credential_gets_its_own_account_and_forgets_the_old_repository_and_etag()
    {
        using GitHubRig rig = await AppAsync();
        string user = GitHubRig.Api("/user");
        rig.Web.Serve(user, 200, """{"login":"octocat","id":123}""", ("ETag", "\"old\""));
        _ = await rig.Parts.Connector.StatusAsync(check: true, Ct);
        rig.Parts.Known.SawDefault(rig.Parts.Tokens.Account, "octo/hello", "old-branch");
        int generation = rig.Parts.Tokens.Generation;
        int identity = rig.Parts.Tokens.Account;
        const string Pasted = "github_pat_other0123456789";
        using var value = new Ag1.Domain.Secrets.SecretValue(Pasted);
        _ = await rig.Secrets.SetAsync(Ag1.Domain.Secrets.SecretNames.ProviderKind, GitHubApi.SecretRef, value, Ct);
        rig.Web.Serve(user, 200, """{"login":"someone","id":456}""");

        GitHubStatusBody status = await rig.Parts.Connector.StatusAsync(check: false, Ct);
        Assert.Equal(("someone", GitHubWays.Token, false), (status.Login, status.Way, status.Renews));
        Assert.Null(status.Problem);
        Assert.Equal(456, rig.Parts.Store.Connection!.UserId);
        Assert.Equal(GitHubTokens.Digest(Pasted), rig.Parts.Store.Connection.TokenDigest);
        Assert.Null(rig.Parts.Store.Connection.RefreshDigest);
        Assert.Null(rig.Parts.Known.DefaultBranch("octo/hello"));
        Assert.Null(ScriptedWeb.HeaderOf(rig.Web.Requests[^1], "If-None-Match"));
        Assert.Equal(identity + 1, rig.Parts.Tokens.Account);
        Assert.False(await rig.Parts.Tokens.RenewAsync(generation, Ct));
        Assert.Empty(rig.SignIns);

        _ = await rig.Secrets.DeleteAsync(Ag1.Domain.Secrets.SecretNames.ProviderKind, GitHubApi.SecretRef, Ct);
        Assert.False((await rig.Parts.Connector.StatusAsync(check: false, Ct)).Connected);
        Assert.Null(rig.Parts.Store.Connection);
        Assert.Equal(identity + 2, rig.Parts.Tokens.Account);
    }

    [Fact]
    public async Task The_github_clis_token_is_read_again_when_github_refuses_the_kept_copy()
    {
        using var rig = new GitHubRig(clientId: null, GitHubRig.Gh);
        await rig.ConnectAsync(GitHubWays.Cli, "gho_old0123456789");
        rig.Programs.Script = static _ => new FakePrograms.Run(0, "gho_new0123456789\n", string.Empty);
        rig.Web.Serve(GitHubRig.Api("/user"), 200, """{"login":"octocat","id":42}""");
        int reads = 0;
        rig.Web.Serve(GitHubRig.Api("/repos/octo/hello"), _ => ++reads == 1
            ? new ScriptedWeb.Answer(401, "{\"message\":\"Bad credentials\"}", [])
            : new ScriptedWeb.Answer(200, "{}", []));

        GitHubAnswer answer = await ReadAsync(rig);

        Assert.Equal(200, answer.Status);
        Assert.Equal("gho_new0123456789", rig.Token);
        FakePrograms.Started asked = Assert.Single(rig.Programs.Starts);
        Assert.Equal(("auth token --hostname github.com", GitHubRig.Home), (asked.Line, asked.Workspace));
        Assert.Equal(GitHubTokens.Digest("gho_new0123456789"), rig.Parts.Store.Connection!.TokenDigest);
    }

    [Theory]
    [InlineData("someone", 10, false)]
    [InlineData("octocat", 10, true)]
    [InlineData("octocat", 0, true)]
    public async Task Changing_the_active_cli_account_does_not_retry_the_request_as_the_new_user(string login, int id, bool recordedId)
    {
        using var rig = new GitHubRig(clientId: null, GitHubRig.Gh);
        await rig.ConnectAsync(GitHubWays.Cli, "gho_old0123456789");
        if (recordedId)
        {
            rig.Parts.Store.Keep(rig.Parts.Store.Connection! with { UserId = 42 });
        }

        rig.Programs.Script = static _ => new FakePrograms.Run(0, "gho_new0123456789\n", string.Empty);
        rig.Web.Serve(GitHubRig.Api("/repos/octo/hello"), 401, "{}");
        rig.Web.Serve(GitHubRig.Api("/user"), 200, $$"""{"login":"{{login}}","id":{{id}}}""");
        GitHubAnswer answer = await ReadAsync(rig);

        Assert.Equal(GitHubFailures.SignedOut, answer.Problem);
        Assert.Equal("gho_old0123456789", rig.Token);
        Assert.Equal(["GET /repos/octo/hello", "GET /user"], rig.Sent);
        Assert.Equal("octocat", rig.Parts.Store.Connection!.Login);
    }

    [Fact]
    public async Task When_the_github_cli_holds_the_very_token_github_refused_the_connection_is_signed_out()
    {
        using var rig = new GitHubRig(clientId: null, GitHubRig.Gh);
        await rig.ConnectAsync(GitHubWays.Cli, "gho_old0123456789");
        rig.Programs.Script = static _ => new FakePrograms.Run(0, "gho_old0123456789", string.Empty);
        rig.Web.Serve(GitHubRig.Api("/repos/octo/hello"), 401, "{\"message\":\"Bad credentials\"}");

        GitHubAnswer answer = await ReadAsync(rig);

        Assert.Equal(GitHubFailures.SignedOut, answer.Problem);
        Assert.Single(rig.Sent);
        Assert.Equal(GitHubFailures.SignedOut, rig.Parts.Store.Connection!.Problem);
    }

    [Fact]
    public async Task A_pasted_token_github_refuses_says_to_make_a_new_one_and_is_not_renewed()
    {
        using var rig = new GitHubRig(clientId: null, GitHubRig.Gh);
        await rig.ConnectAsync(GitHubWays.Token, "github_pat_0123456789");
        rig.Web.Serve(GitHubRig.Api("/repos/octo/hello"), 401, "{\"message\":\"Bad credentials\"}");

        GitHubAnswer answer = await ReadAsync(rig);

        Assert.Equal(GitHubFailures.TokenRefused, answer.Problem);
        Assert.Empty(rig.Programs.Starts);
        Assert.Single(rig.Sent);
    }
}
