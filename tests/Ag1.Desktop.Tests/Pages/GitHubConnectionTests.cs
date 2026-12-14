using Ag1.Contracts.Ipc;
using Ag1.Desktop.Presentation.Pages;
using Ag1.Desktop.Tests.Support;

namespace Ag1.Desktop.Tests.Pages;

/// <summary>
/// Settings → GitHub's account against a scripted GitHub (<see cref="GitHubSamples"/>): one "Connect GitHub" by AG1 Sharp's app, else by
/// the GitHub CLI, else two ways forward; the code copied and GitHub opened at once, polled at the Host's interval, cancelled; who is
/// connected and how, by each way; what is left after a disconnect; refusals in plain words, never the words of how AG1 Sharp is built;
/// and a window that is not the owner's changing nothing.
/// </summary>
public sealed class GitHubConnectionTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static readonly GitHubClock Clock = new(new DateTimeOffset(2026, 12, 3, 14, 0, 0, TimeSpan.Zero));

    private static (GitHubConnectionViewModel Page, SampleSettingsCalls Host, GitHubSamples GitHub, GitHubDeskRecorder Desk) Make(GitHubStatusBody status, bool owner = true)
    {
        var host = new SampleSettingsCalls(owner);
        var github = new GitHubSamples { Status = status };
        github.Install(host);
        var desk = new GitHubDeskRecorder();
        return (new GitHubConnectionViewModel(host, new InlineUi(), Clock) { Desk = desk }, host, github, desk);
    }

    private static string[] Methods(SampleSettingsCalls host) => [.. host.Sent.Select(static sent => sent.Method)];

    /// <summary>Every sentence the account shows in the state the page is in.</summary>
    private static string[] Visible(GitHubConnectionViewModel page) =>
    [
        GitHubAccountWords.NotConnected(page.Status), page.Note, page.ReadOnlyWords, page.Term,
        .. page.Status is { Connected: true } status ? [GitHubAccountWords.ConnectedWith(status), GitHubAccountWords.Clean(status.Permissions, string.Empty)] : Array.Empty<string>(),
        .. page.Connecting is { } flow ? [GitHubAccountWords.Waiting(flow, page.CodeCopied)] : Array.Empty<string>(),
    ];

    private static void NeverHidden(GitHubConnectionViewModel page)
    {
        foreach (string words in Visible(page))
        {
            foreach (string hidden in GitHubAccountWords.Hidden)
            {
                Assert.DoesNotContain(hidden, words, StringComparison.OrdinalIgnoreCase);
            }
        }
    }

    [Fact]
    public async Task With_the_app_one_Connect_GitHub_takes_the_app_and_the_cli_waits_under_other_ways()
    {
        (GitHubConnectionViewModel page, _, _, _) = Make(GitHubSamples.NotConnected(app: true, cli: true));
        await page.LoadAsync(Ct);

        Assert.Equal((false, GitHubWays.Device, true), (page.IsConnected, page.PrimaryWay, GitHubAccountWords.CliInFold(page.Status)));
        Assert.Equal("Connect your GitHub account, then choose what models may do in each repository. You approve it on GitHub; AG1 Sharp never sees your password.", GitHubAccountWords.NotConnected(page.Status));
        Assert.Equal("Connect GitHub", GitHubAccountWords.Connect);
        NeverHidden(page);
    }

    [Fact]
    public async Task With_only_the_cli_Connect_GitHub_takes_the_cli_and_nothing_names_the_app_not_offered()
    {
        (GitHubConnectionViewModel page, SampleSettingsCalls host, _, _) = Make(GitHubSamples.NotConnected(app: false, cli: true));
        await page.LoadAsync(Ct);

        Assert.Equal((GitHubWays.Cli, false), (page.PrimaryWay, GitHubAccountWords.CliInFold(page.Status)));
        NeverHidden(page);
        string detail = page.Status!.Ways.Single(static way => string.Equals(way.Id, GitHubWays.Device, StringComparison.Ordinal)).Detail;
        Assert.Contains("not set up", detail, StringComparison.OrdinalIgnoreCase);
        Assert.Equal("fallback", GitHubAccountWords.Clean(detail, "fallback"));

        Assert.True(await page.ConnectAsync(null, Ct));
        Assert.Equal(new GitHubConnectStartBody(GitHubWays.Cli), host.Sent.Last(static sent => string.Equals(sent.Method, GitHubMethods.ConnectStart, StringComparison.Ordinal)).Body);
    }

    [Fact]
    public async Task With_neither_one_sentence_names_the_two_ways_forward_and_connect_sends_nothing()
    {
        (GitHubConnectionViewModel page, SampleSettingsCalls host, _, GitHubDeskRecorder desk) = Make(GitHubSamples.NotConnected(app: false, cli: false));
        await page.LoadAsync(Ct);

        Assert.Null(page.PrimaryWay);
        Assert.Equal("To connect GitHub, install the GitHub CLI, or paste a token you made on GitHub.", GitHubAccountWords.NotConnected(page.Status));
        Assert.Equal("https://cli.github.com/", GitHubAccountWords.CliPage.AbsoluteUri);
        Assert.True(page.Open(GitHubAccountWords.CliPage.AbsoluteUri));
        Assert.Equal([GitHubAccountWords.CliPage], desk.Opened);
        NeverHidden(page);

        Assert.False(await page.ConnectAsync(null, Ct));
        Assert.Equal([GitHubMethods.Status], Methods(host));
    }

    [Fact]
    public async Task Connecting_copies_the_code_and_opens_GitHub_at_once_then_polls_at_the_hosts_interval_until_connected()
    {
        (GitHubConnectionViewModel page, SampleSettingsCalls host, _, GitHubDeskRecorder desk) = Make(GitHubSamples.NotConnected(app: true, cli: true));
        await page.LoadAsync(Ct);

        Assert.True(await page.ConnectAsync(null, Ct));
        Assert.Equal(new GitHubConnectStartBody(GitHubWays.Device), host.Sent[^1].Body);
        Assert.Equal((GitHubSamples.Code, true, TimeSpan.FromSeconds(5)), (page.Connecting!.Code, page.CodeCopied, page.PollEvery));
        Assert.Equal([GitHubSamples.Code], desk.Copied);
        Assert.Equal([new Uri(GitHubSamples.DevicePage)], desk.Opened);
        Assert.Equal("GitHub opened in your browser. Paste the code there and approve. This page goes on by itself once you do.", GitHubAccountWords.Waiting(page.Connecting, page.CodeCopied));
        Assert.False(await page.ConnectAsync(null, Ct));

        // Still waiting: the answer has no code, the code stays shown, and the Host asks for a slower pace.
        Assert.True(await page.PollAsync(Ct));
        Assert.Equal((GitHubSamples.Code, GitHubSamples.DevicePage, TimeSpan.FromSeconds(10)), (page.Connecting!.Code, page.Connecting.Page, page.PollEvery));

        Assert.False(await page.PollAsync(Ct));
        Assert.Equal((true, (GitHubConnectBody?)null, false), (page.IsConnected, page.Connecting, page.CodeCopied));
        Assert.Equal("Connected as octocat.", page.Note);
        Assert.Contains(GitHubMethods.AccessRead, Methods(host), StringComparer.Ordinal);
        Assert.Equal(30, page.Repositories.Count);
        Assert.Single(desk.Opened);
    }

    [Fact]
    public async Task A_code_the_clipboard_refused_says_so_and_is_copied_again_on_demand_and_cancel_stops_it()
    {
        (GitHubConnectionViewModel page, SampleSettingsCalls host, _, GitHubDeskRecorder desk) = Make(GitHubSamples.NotConnected(app: true, cli: false));
        await page.LoadAsync(Ct);
        desk.Takes = false;

        Assert.True(await page.ConnectAsync(null, Ct));
        Assert.False(page.CodeCopied);
        Assert.StartsWith("GitHub opened in your browser. Enter this code there", GitHubAccountWords.Waiting(page.Connecting!, page.CodeCopied), StringComparison.Ordinal);
        desk.Takes = true;
        page.CopyAgain();
        Assert.True(page.CodeCopied);

        await page.CancelAsync(Ct);
        Assert.Equal(new GitHubFlowBody("flow-1"), host.Sent.Single(static sent => string.Equals(sent.Method, GitHubMethods.ConnectCancel, StringComparison.Ordinal)).Body);
        Assert.Equal(((GitHubConnectBody?)null, false, "Stopped. GitHub was not connected."), (page.Connecting, page.CodeCopied, page.Note));
        Assert.False(await page.PollAsync(Ct));
    }

    [Fact]
    public async Task A_failed_or_expired_code_and_a_refused_start_are_said_in_plain_words_never_how_it_is_built()
    {
        (GitHubConnectionViewModel page, SampleSettingsCalls host, _, _) = Make(GitHubSamples.NotConnected(app: true, cli: true));
        await page.LoadAsync(Ct);

        _ = host.Refuse(GitHubMethods.ConnectStart, "The device flow is not set up: no client id");
        Assert.False(await page.ConnectAsync(null, Ct));
        Assert.Equal(GitHubAccountWords.Refused, page.Note);

        new GitHubSamples { Status = page.Status!, WaitingPolls = 0 }.Install(host);
        _ = host.On<GitHubFlowBody, GitHubConnectBody>(GitHubMethods.ConnectPoll, body => new GitHubConnectBody(body.FlowId, GitHubWays.Device, "failed", "The device flow failed."));
        Assert.True(await page.ConnectAsync(null, Ct));
        Assert.False(await page.PollAsync(Ct));
        Assert.Equal(GitHubAccountWords.Refused, page.Note);

        _ = host.On<GitHubFlowBody, GitHubConnectBody>(GitHubMethods.ConnectPoll, body => new GitHubConnectBody(body.FlowId, GitHubWays.Device, "expired", "Expired."));
        Assert.True(await page.ConnectAsync(null, Ct));
        Assert.False(await page.PollAsync(Ct));
        Assert.Equal("The code expired before it was approved. Choose Connect GitHub to get a new one.", page.Note);
        NeverHidden(page);
    }

    [Fact]
    public async Task Connected_by_the_app_shows_initials_name_how_what_it_may_do_until_when_and_each_installation()
    {
        (GitHubConnectionViewModel page, _, _, GitHubDeskRecorder desk) = Make(GitHubSamples.ConnectedBy(app: true, cli: true, GitHubWays.Device));
        await page.LoadAsync(Ct);
        GitHubStatusBody status = page.Status!;

        Assert.Equal(("MO", "Mona Lisa Octocat", "@octocat"), (GitHubAccountWords.Initials(status), GitHubAccountWords.AccountName(status), GitHubAccountWords.AccountLogin(status)));
        Assert.Equal("Connected with AG1 Sharp's GitHub app", GitHubAccountWords.ConnectedWith(status));
        Assert.Equal("Renews by itself until 3 June 2027", page.Term);
        Assert.Equal(["Your account: 4 repositories", "acme: all repositories"], status.Installations!.Select(static installation => installation.Words), StringComparer.Ordinal);

        Assert.True(page.Open(status.Installations![1].ChangePage));
        Assert.False(page.Open("https://example.com/settings"));
        Assert.False(page.Open("http://github.com/settings"));
        Assert.Equal([new Uri("https://github.com/organizations/acme/settings/installations/2")], desk.Opened);
        NeverHidden(page);
    }

    [Fact]
    public async Task Connected_by_the_cli_or_by_a_token_says_how_and_when_a_token_expires()
    {
        (GitHubConnectionViewModel cli, _, _, _) = Make(GitHubSamples.ConnectedBy(app: false, cli: true, GitHubWays.Cli));
        await cli.LoadAsync(Ct);
        Assert.Equal(("Connected with the GitHub CLI", string.Empty, "Everything your account can do in its repositories (repo, read:org)"), (GitHubAccountWords.ConnectedWith(cli.Status!), cli.Term, cli.Status!.Permissions));

        (GitHubConnectionViewModel token, _, _, _) = Make(GitHubSamples.ConnectedBy(app: false, cli: false, GitHubWays.Token));
        await token.LoadAsync(Ct);
        Assert.Equal(("Connected with a token", "Expires 31 January 2027", "O", "octocat", string.Empty), (GitHubAccountWords.ConnectedWith(token.Status!), token.Term, GitHubAccountWords.Initials(token.Status!), GitHubAccountWords.AccountName(token.Status!), GitHubAccountWords.AccountLogin(token.Status!)));
        Assert.Equal("Connected with a token", GitHubAccountWords.ConnectedWith(token.Status! with { WayWords = "the device flow token" }));
    }

    [Fact]
    public async Task A_disconnect_shows_what_is_left_on_GitHub_and_where_and_forgets_the_table_and_the_list()
    {
        (GitHubConnectionViewModel page, SampleSettingsCalls host, _, _) = Make(GitHubSamples.ConnectedBy(app: true, cli: true, GitHubWays.Device));
        await page.LoadAsync(Ct);
        Assert.NotNull(page.Access);

        Assert.True(await page.DisconnectAsync(Ct));

        Assert.Equal(GitHubMethods.Disconnect, host.Sent.Last(static sent => string.Equals(sent.Method, GitHubMethods.Disconnect, StringComparison.Ordinal)).Method);
        Assert.Equal((false, (GitHubAccessBody?)null, 0, 0), (page.IsConnected, page.Access, page.Repositories.Count, page.Activity.Rows.Count));
        Assert.Equal("AG1 Sharp's GitHub app is still installed on your account. Remove it on GitHub if you no longer want it there.", page.Status!.Next);
        Assert.Equal([new GitHubLinkBody("Remove the app on GitHub", "https://github.com/settings/installations")], page.Status.Links!);
        Assert.Equal("Disconnected. Your other apps stay signed in to GitHub.", page.Note);
        Assert.Equal(GitHubWays.Device, page.PrimaryWay);
    }

    [Fact]
    public async Task A_window_that_is_not_the_owners_reads_the_connection_and_sends_nothing_more()
    {
        (GitHubConnectionViewModel page, SampleSettingsCalls host, _, GitHubDeskRecorder desk) = Make(GitHubSamples.ConnectedBy(app: true, cli: true, GitHubWays.Device), owner: false);
        await page.LoadAsync(Ct);

        Assert.False(await page.DisconnectAsync(Ct));
        Assert.False(await page.ConnectAsync(GitHubWays.Cli, Ct));
        Assert.False(await page.SetDefaultAsync("none", Ct));
        Assert.False(await page.SetCapAsync(local: true, "read", Ct));
        Assert.False(await page.SetRepositoryAsync("octocat/site", "write", Ct));
        await page.Activity.LoadAsync(Ct);
        page.Activity.AskClear();
        Assert.False(await page.Activity.ClearAsync(Ct));

        Assert.Equal([GitHubMethods.Status], Methods(host));
        Assert.Equal((true, (GitHubAccessBody?)null, false), (page.IsConnected, page.Access, page.CanChange));
        Assert.StartsWith("Only the window AG1 Sharp opened for you", page.ReadOnlyWords, StringComparison.Ordinal);
        Assert.Empty(desk.Opened);
    }
}
