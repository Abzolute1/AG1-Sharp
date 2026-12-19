using Ag1.Contracts.Ipc;
using Ag1.Desktop.Presentation.Pages;
using Ag1.Desktop.Tests.Support;

namespace Ag1.Desktop.Tests.Pages;

/// <summary>
/// Settings → GitHub → Recent activity against a scripted record (<see cref="GitHubSamples"/>): the newest ten, each said with its
/// repository, model, result, time in local words and GitHub's page; "Show all" bringing up to two hundred; Clear only after the owner
/// confirms it; and a refusal in plain words.
/// </summary>
public sealed class GitHubActivityTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 3, 14, 0, 0, TimeSpan.Zero);

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static async Task<(GitHubConnectionViewModel Page, SampleSettingsCalls Host, GitHubSamples GitHub, GitHubDeskRecorder Desk)> ConnectedAsync(int entries)
    {
        var host = new SampleSettingsCalls();
        var github = new GitHubSamples { Status = GitHubSamples.ConnectedBy(app: false, cli: true, GitHubWays.Cli) };
        for (int index = github.Activity.Count; index < entries; index++)
        {
            github.Activity.Add(new GitHubActivityEntryBody("2025-06-01T08:00:00Z", "octocat/notes", "Read the file README.md", "Done", Write: false));
        }

        github.Install(host);
        var desk = new GitHubDeskRecorder();
        var page = new GitHubConnectionViewModel(host, new InlineUi(), new GitHubClock(Now)) { Desk = desk };
        await page.LoadAsync(Ct);
        return (page, host, github, desk);
    }

    [Fact]
    public async Task The_newest_ten_are_said_with_where_who_how_and_when_and_open_their_page_on_GitHub()
    {
        (GitHubConnectionViewModel page, SampleSettingsCalls host, _, GitHubDeskRecorder desk) = await ConnectedAsync(entries: 14);
        GitHubActivityViewModel activity = page.Activity;

        Assert.Equal(new GitHubActivityListBody(Limit: 10), host.Sent.Last(static sent => string.Equals(sent.Method, GitHubMethods.ActivityList, StringComparison.Ordinal)).Body);
        Assert.Equal((10, 14, true, true), (activity.Rows.Count, activity.Total, activity.CanShowAll, activity.CanClear));
        Assert.Equal("Showing 10 of 14. AG1 Sharp keeps the last 500.", activity.CountLine);

        GitHubActivityRow first = activity.Rows[0];
        Assert.Equal(("Opened pull request #41", "Today, 13:05", "octocat/site · Qwen 3.6 35B-A3B · Done"), (first.What, first.When, first.Line));
        Assert.Equal("Opened pull request #41 in octocat/site by Qwen 3.6 35B-A3B, Today, 13:05: Done", first.AccessibleName);
        Assert.Equal(("Yesterday, 16:20", (Uri?)null), (activity.Rows[2].When, activity.Rows[2].Link));
        Assert.Equal("1 Jun 2025", activity.Rows[3].When);
        Assert.Equal("28 Nov, 09:30", GitHubActivityRow.WhenWords("2026-11-28T09:30:00Z", Now, TimeZoneInfo.Utc));

        Assert.True(page.Open(first.Link!.AbsoluteUri));
        Assert.Equal([new Uri("https://github.com/octocat/site/pull/41")], desk.Opened);

        await activity.ShowAllAsync(Ct);
        Assert.Equal(new GitHubActivityListBody(Limit: 200), host.Sent[^1].Body);
        Assert.Equal((14, false), (activity.Rows.Count, activity.CanShowAll));
    }

    [Fact]
    public async Task Clear_uses_the_activity_reply_even_if_the_following_read_fails()
    {
        (GitHubConnectionViewModel page, SampleSettingsCalls host, _, _) = await ConnectedAsync(entries: 3);
        var wire = IpcBody.Encode(new GitHubActivityBody([], 0, 1000));
        _ = host.On<EmptyBody, GitHubActivityBody>(GitHubMethods.ActivityClear, _ => IpcBody.Decode<GitHubActivityBody>(wire));
        _ = host.Refuse(GitHubMethods.ActivityList, "Unavailable");

        page.Activity.AskClear();
        Assert.True(await page.Activity.ClearAsync(Ct));
        Assert.Equal((0, 1000), (page.Activity.Total, page.Activity.Kept));
        Assert.Empty(page.Activity.Rows);
        Assert.Equal("Cleared. New activity is listed here from now on.", page.Note);
    }

    [Fact]
    public async Task Clear_empties_the_record_only_after_the_owner_confirms_it()
    {
        (GitHubConnectionViewModel page, SampleSettingsCalls host, GitHubSamples github, _) = await ConnectedAsync(entries: 3);
        GitHubActivityViewModel activity = page.Activity;

        Assert.False(await activity.ClearAsync(Ct));
        activity.AskClear();
        Assert.True(activity.ConfirmingClear);
        activity.Keep();
        Assert.False(await activity.ClearAsync(Ct));
        Assert.DoesNotContain(host.Sent, static sent => string.Equals(sent.Method, GitHubMethods.ActivityClear, StringComparison.Ordinal));
        Assert.StartsWith("Clear the record of what models did on GitHub? This cannot be undone.", GitHubActivityViewModel.ClearQuestion, StringComparison.Ordinal);

        activity.AskClear();
        Assert.True(await activity.ClearAsync(Ct));

        Assert.Single(host.Sent, static sent => string.Equals(sent.Method, GitHubMethods.ActivityClear, StringComparison.Ordinal));
        Assert.Empty(github.Activity);
        Assert.Equal((0, 0, false, false), (activity.Rows.Count, activity.Total, activity.CanClear, activity.ConfirmingClear));
        Assert.Equal("Nothing yet. What models do on GitHub is listed here, newest first.", activity.CountLine);
        Assert.Equal("Cleared. New activity is listed here from now on.", page.Note);
    }

    [Fact]
    public async Task A_record_that_cannot_be_read_is_said_plainly_and_the_page_stays()
    {
        var host = new SampleSettingsCalls();
        new GitHubSamples { Status = GitHubSamples.ConnectedBy(app: true, cli: false, GitHubWays.Device) }.Install(host);
        _ = host.Refuse(GitHubMethods.ActivityList, "The record of GitHub activity could not be read");
        var page = new GitHubConnectionViewModel(host, new InlineUi(), new GitHubClock(Now));

        await page.LoadAsync(Ct);

        Assert.True(page.IsReady);
        Assert.Equal(("The record of GitHub activity could not be read.", false, string.Empty), (page.Note, page.Activity.Read, page.Activity.CountLine));
    }
}
