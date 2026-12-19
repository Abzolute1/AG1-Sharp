using System.Globalization;
using Ag1.Contracts.Ipc;

namespace Ag1.Desktop.Presentation.Pages;

/// <summary>
/// A scripted GitHub for Settings → GitHub (the gallery and the tests): the ways this PC offers, a connection made through a one-time
/// code that is approved after a few polls, a disconnect that says what is left on GitHub, a list of made-up repositories a page of 30 at
/// a time, the access table kept as set, and a record of activity. Each answer reads the state at the time it is asked.
/// </summary>
public sealed class GitHubSamples
{
    /// <summary>The page GitHub's own sign-in opens.</summary>
    public const string DevicePage = "https://github.com/login/device";

    /// <summary>The one-time code the sign-in shows.</summary>
    public const string Code = "WDJB-MJHT";

    private readonly Lock _gate = new();

    /// <summary>The connection as it stands.</summary>
    public GitHubStatusBody Status { get; set; } = ConnectedBy(app: true, cli: true, way: GitHubWays.Device);

    /// <summary>The access table as it stands.</summary>
    public GitHubAccessBody Table { get; set; } = new("write", []);

    /// <summary>How many repositories the account has.</summary>
    public int Repositories { get; set; } = 42;

    /// <summary>How many polls still answer "waiting" before the connection is approved.</summary>
    public int WaitingPolls { get; set; } = 1;

    /// <summary>The record of activity, newest first.</summary>
    public IList<GitHubActivityEntryBody> Activity { get; } =
    [
        new("2026-12-03T13:05:00Z", "octocat/site", "Opened pull request #41", "Done", Write: true, "Qwen 3.6 35B-A3B", Status: 201, Link: "https://github.com/octocat/site/pull/41"),
        new("2026-12-03T12:58:00Z", "octocat/site", "Read issue #12", "Done", Write: false, "Qwen 3.6 35B-A3B", Status: 200, Link: "https://github.com/octocat/site/issues/12"),
        new("2026-12-02T16:20:00Z", "acme/api", "Merge pull request #7", "Refused by your settings", Write: true, "Claude Sonnet 5.5"),
    ];

    /// <summary>The ways to connect: AG1 Sharp's app when <paramref name="app"/>, the GitHub CLI when <paramref name="cli"/>, a token always.</summary>
    public static IReadOnlyList<GitHubWayBody> Ways(bool app, bool cli) =>
    [
        new(GitHubWays.Device, "GitHub sign-in", app, app ? "Opens GitHub to approve AG1 Sharp's GitHub app." : "Not set up in this build: no client id for the device flow."),
        new(GitHubWays.Cli, "GitHub CLI", cli, cli ? "Signs in through your browser with the GitHub CLI." : "The GitHub CLI is not installed. Get it from cli.github.com."),
        new(GitHubWays.Token, "Token", Available: true, "Paste a fine-grained token."),
    ];

    /// <summary>Not connected, with the ways <paramref name="app"/> and <paramref name="cli"/> say.</summary>
    public static GitHubStatusBody NotConnected(bool app, bool cli) => new(Connected: false, "Not connected", [], Ways(app, cli));

    /// <summary>Connected as Mona Lisa Octocat by <paramref name="way"/>.</summary>
    public static GitHubStatusBody ConnectedBy(bool app, bool cli, string way) => way switch
    {
        GitHubWays.Device => new(true, "Connected as octocat with AG1 Sharp's GitHub app", [], Ways(app, cli), "octocat", "Mona Lisa Octocat", way, "GitHub app user token", "2027-06-03T10:00:00Z", WayWords: "AG1 Sharp's GitHub app", Permissions: "Reads code, issues and pull requests; writes issues, pull requests and branches", Renews: true, Installations:
        [
            new(1, "octocat", Organization: false, AllRepositories: false, "Your account: 4 repositories", "https://github.com/settings/installations/1", Repositories: 4),
            new(2, "acme", Organization: true, AllRepositories: true, "acme: all repositories", "https://github.com/organizations/acme/settings/installations/2"),
        ]),
        GitHubWays.Cli => new(true, "Connected as octocat with the GitHub CLI", ["repo", "read:org"], Ways(app, cli), "octocat", "Mona Lisa Octocat", way, "OAuth token (GitHub CLI)", WayWords: "the GitHub CLI", Permissions: "Everything your account can do in its repositories (repo, read:org)"),
        _ => new(true, "Connected as octocat with a token", [], Ways(app, cli), "octocat", null, way, "Fine-grained personal access token", "2027-01-31T00:00:00Z", WayWords: "a token", Permissions: "What the token allows; GitHub does not list a fine-grained token's permissions"),
    };

    /// <summary>The repository at <paramref name="index"/>: private when even.</summary>
    public static GitHubRepoBody Repository(int index) =>
        new("octocat/repo-" + index.ToString("000", CultureInfo.InvariantCulture), index % 2 == 0, "write", Rule: false, "admin", "Made-up repository number " + index.ToString(CultureInfo.InvariantCulture));

    /// <summary>Adds the answers of <c>github.*</c> to <paramref name="calls"/>.</summary>
    public void Install(SampleSettingsCalls calls)
    {
        ArgumentNullException.ThrowIfNull(calls);
        _ = calls.On<GitHubStatusRequestBody, GitHubStatusBody>(GitHubMethods.Status, _ => Locked(() => Status))
            .On<GitHubConnectStartBody, GitHubConnectBody>(GitHubMethods.ConnectStart, body => new GitHubConnectBody("flow-1", body.Way ?? GitHubWays.Device, "waiting", "Enter the code on GitHub.", Code, DevicePage, "2026-12-03T13:35:00Z", IntervalSeconds: 5))
            .On<GitHubFlowBody, GitHubConnectBody>(GitHubMethods.ConnectPoll, body => Locked(() => Poll(body)))
            .On<GitHubFlowBody, GitHubConnectBody>(GitHubMethods.ConnectCancel, body => new GitHubConnectBody(body.FlowId, GitHubWays.Device, "cancelled", "Stopped."))
            .On<EmptyBody, GitHubStatusBody>(GitHubMethods.Disconnect, _ => Locked(Disconnect))
            .On<GitHubReposListBody, GitHubReposBody>(GitHubMethods.ReposList, List)
            .On<EmptyBody, GitHubAccessBody>(GitHubMethods.AccessRead, _ => Locked(() => Table with { Explanation = "The most exact rule decides." }))
            .On<GitHubAccessBody, GitHubAccessBody>(GitHubMethods.AccessSet, body => Locked(() => Table = body with { Explanation = "The most exact rule decides." }))
            .On<GitHubActivityListBody, GitHubActivityBody>(GitHubMethods.ActivityList, body => Locked(() => new GitHubActivityBody([.. Activity.Take(body.Limit ?? 50)], Activity.Count, 500)))
            .On<EmptyBody, GitHubActivityBody>(GitHubMethods.ActivityClear, _ => Locked(() =>
            {
                Activity.Clear();
                return new GitHubActivityBody([], 0, 500);
            }));
    }

    private GitHubConnectBody Poll(GitHubFlowBody body)
    {
        if (WaitingPolls-- > 0)
        {
            return new GitHubConnectBody(body.FlowId, GitHubWays.Device, "waiting", "Waiting for you on GitHub.", IntervalSeconds: 10);
        }

        Status = ConnectedBy(Offers(GitHubWays.Device), Offers(GitHubWays.Cli), Offers(GitHubWays.Device) ? GitHubWays.Device : GitHubWays.Cli);
        return new GitHubConnectBody(body.FlowId, Status.Way!, "connected", "Connected as octocat.", Status: Status);
    }

    internal Action? ForgetToken { get; init; }

    private GitHubStatusBody Disconnect()
    {
        ForgetToken?.Invoke();
        bool app = Offers(GitHubWays.Device);
        Status = NotConnected(app, Offers(GitHubWays.Cli)) with
        {
            Next = app ? "AG1 Sharp's GitHub app is still installed on your account. Remove it on GitHub if you no longer want it there." : null,
            Links = app ? [new GitHubLinkBody("Remove the app on GitHub", "https://github.com/settings/installations")] : null,
        };
        return Status;
    }

    private GitHubReposBody List(GitHubReposListBody body)
    {
        GitHubRepoBody[] matching = [.. Enumerable.Range(1, Repositories).Select(Repository).Where(repository => body.Query is null || repository.FullName.Contains(body.Query, StringComparison.OrdinalIgnoreCase))];
        int page = Math.Max(1, body.Page ?? 1);
        int pages = Math.Max(1, (matching.Length + 29) / 30);
        return new GitHubReposBody([.. matching.Skip((page - 1) * 30).Take(30)], ["octocat", "acme"], matching.Length, page, pages, "2026-12-03T13:20:00Z");
    }

    private bool Offers(string way) => GitHubAccountWords.Available(Status, way);

    private T Locked<T>(Func<T> read)
    {
        lock (_gate)
        {
            return read();
        }
    }
}
