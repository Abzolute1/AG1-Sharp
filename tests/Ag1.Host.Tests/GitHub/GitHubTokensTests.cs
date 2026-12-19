using Ag1.Contracts.Ipc;
using Ag1.Domain.GitHub;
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
    public async Task The_github_clis_token_is_read_again_when_github_refuses_the_kept_copy()
    {
        using var rig = new GitHubRig(clientId: null, GitHubRig.Gh);
        await rig.ConnectAsync(GitHubWays.Cli, "gho_old0123456789");
        rig.Programs.Script = static _ => new FakePrograms.Run(0, "gho_new0123456789\n", string.Empty);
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
