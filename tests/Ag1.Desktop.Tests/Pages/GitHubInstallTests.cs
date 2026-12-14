using Ag1.Contracts.Ipc;
using Ag1.Desktop.Presentation.Pages;
using Ag1.Desktop.Tests.Support;

namespace Ag1.Desktop.Tests.Pages;

/// <summary>
/// Settings → GitHub when AG1 Sharp's app is authorised but installed on no account: one sentence, the install page taken from the
/// Host's links (never a slug written into the window), and Check again asking GitHub anew before the table and the repositories are
/// read again; once installed, the same link stays as "Add an account on GitHub".
/// </summary>
public sealed class GitHubInstallTests
{
    /// <summary>A made-up app, so a page found here can only have come from the Host's links.</summary>
    private const string InstallPage = "https://github.com/apps/made-up-app/installations/new";

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static readonly GitHubLinkBody Install = new("Install AG1 Sharp on your repositories", InstallPage);

    private static GitHubStatusBody NotInstalled(params GitHubLinkBody[] links) =>
        GitHubSamples.ConnectedBy(app: true, cli: true, GitHubWays.Device) with { Installations = [], Links = links };

    private static (GitHubConnectionViewModel Page, SampleSettingsCalls Host, GitHubSamples GitHub, GitHubDeskRecorder Desk) Make(GitHubStatusBody status)
    {
        var host = new SampleSettingsCalls(true);
        var github = new GitHubSamples { Status = status };
        github.Install(host);
        var desk = new GitHubDeskRecorder();
        return (new GitHubConnectionViewModel(host, new InlineUi(), new GitHubClock(new DateTimeOffset(2026, 12, 3, 14, 0, 0, TimeSpan.Zero))) { Desk = desk }, host, github, desk);
    }

    [Fact]
    public async Task Installed_on_no_account_the_page_says_so_in_one_sentence_and_the_button_opens_the_hosts_install_page()
    {
        var remove = new GitHubLinkBody("Remove the app on GitHub", "https://github.com/settings/installations");
        (GitHubConnectionViewModel page, _, _, GitHubDeskRecorder desk) = Make(NotInstalled(remove, Install));
        await page.LoadAsync(Ct);

        Assert.True(page.NotInstalled);
        Assert.Equal("AG1 Sharp's GitHub app is not installed on any of your accounts yet, so it can see no repositories.", GitHubAccountWords.NotInstalledLine);
        GitHubLinkBody link = Assert.IsType<GitHubLinkBody>(GitHubAccountWords.InstallLink(page.Status));
        Assert.Equal(InstallPage, link.Page);

        Assert.True(page.Open(link.Page));
        Assert.Equal([new Uri(InstallPage)], desk.Opened);
        foreach (string hidden in GitHubAccountWords.Hidden)
        {
            Assert.DoesNotContain(hidden, GitHubAccountWords.NotInstalledLine, StringComparison.OrdinalIgnoreCase);
        }
    }

    [Fact]
    public async Task Without_an_install_link_from_the_host_there_is_no_page_to_open()
    {
        (GitHubConnectionViewModel page, _, _, _) = Make(NotInstalled(new GitHubLinkBody("Remove the app on GitHub", "https://github.com/settings/installations")));
        await page.LoadAsync(Ct);

        Assert.True(page.NotInstalled);
        Assert.Null(GitHubAccountWords.InstallLink(page.Status));
    }

    [Fact]
    public async Task Check_again_asks_github_anew_then_reads_the_table_and_the_repositories()
    {
        (GitHubConnectionViewModel page, SampleSettingsCalls host, GitHubSamples github, _) = Make(NotInstalled(Install));
        await page.LoadAsync(Ct);
        Assert.Equal(new GitHubStatusRequestBody(), host.Sent.First(static sent => string.Equals(sent.Method, GitHubMethods.Status, StringComparison.Ordinal)).Body);

        github.Status = GitHubSamples.ConnectedBy(app: true, cli: true, GitHubWays.Device) with { Links = [Install] };
        int before = host.Sent.Count;
        await page.CheckAsync(Ct);

        var sent = host.Sent.Skip(before).ToList();
        Assert.Equal(GitHubMethods.Status, sent[0].Method);
        Assert.Equal(new GitHubStatusRequestBody(Check: true), sent[0].Body);
        Assert.Equal([GitHubMethods.AccessRead, GitHubMethods.ReposList], sent.Skip(1).Take(2).Select(static call => call.Method), StringComparer.Ordinal);
        Assert.False(page.NotInstalled);
        Assert.Equal(42, page.Page?.Total);

        await page.LoadAsync(Ct);
        Assert.Equal(new GitHubStatusRequestBody(), host.Sent.Last(static call => string.Equals(call.Method, GitHubMethods.Status, StringComparison.Ordinal)).Body);
    }

    [Fact]
    public async Task Once_installed_the_install_link_stays_for_another_account_and_other_ways_never_count_as_not_installed()
    {
        (GitHubConnectionViewModel page, _, GitHubSamples github, _) = Make(GitHubSamples.ConnectedBy(app: true, cli: true, GitHubWays.Device) with { Links = [Install] });
        await page.LoadAsync(Ct);
        Assert.False(page.NotInstalled);
        Assert.Equal(InstallPage, GitHubAccountWords.InstallLink(page.Status)?.Page);

        github.Status = GitHubSamples.ConnectedBy(app: true, cli: true, GitHubWays.Cli) with { Installations = [] };
        await page.LoadAsync(Ct);
        Assert.False(page.NotInstalled);
    }
}
