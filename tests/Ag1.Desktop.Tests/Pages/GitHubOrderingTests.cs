using Ag1.Contracts.Ipc;
using Ag1.Desktop.Presentation.Pages;
using Ag1.Desktop.Tests.Support;

namespace Ag1.Desktop.Tests.Pages;

public sealed class GitHubOrderingTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task A_waiting_poll_cannot_restore_the_code_after_cancel()
    {
        var host = MakeHost(connected: false);
        var page = new GitHubConnectionViewModel(host, new InlineUi());
        await page.LoadAsync(Ct);
        Assert.True(await page.ConnectAsync(null, Ct));
        GitHubConnectBody waiting = Assert.IsType<GitHubConnectBody>(page.Connecting);
        TaskCompletionSource<object> reply = host.Delay(GitHubMethods.ConnectPoll);
        Task<bool> poll = page.PollAsync(Ct);
        Assert.False(poll.IsCompleted);
        await page.CancelAsync(Ct);
        reply.SetResult(waiting);
        Assert.False(await poll);
        Assert.Null(page.Connecting);
        Assert.False(page.CodeCopied);
    }

    [Fact]
    public async Task A_late_permission_read_never_restores_a_disconnected_accounts_table()
    {
        var host = MakeHost();
        var page = new GitHubConnectionViewModel(host, new InlineUi());
        await page.LoadAsync(Ct);
        Assert.NotNull(page.Access);
        TaskCompletionSource<object> reply = host.Delay(GitHubMethods.AccessRead);
        Task reload = page.LoadAsync(Ct);
        Assert.False(reload.IsCompleted);
        Assert.True(await page.DisconnectAsync(Ct));
        reply.SetResult(new GitHubAccessBody("write", []));
        await reload;
        Assert.Null(page.Access);
        Assert.Null(page.Page);
        Assert.Empty(page.Repositories);
        Assert.False(page.IsConnected);
        Assert.False(await page.SetCapAsync(local: true, "write", Ct));
        Assert.DoesNotContain(host.Calls.Sent, static call => string.Equals(call.Method, GitHubMethods.AccessSet, StringComparison.Ordinal));
    }

    [Fact]
    public async Task An_edit_queued_during_a_refresh_applies_to_the_table_that_came_back()
    {
        var host = MakeHost();
        var page = new GitHubConnectionViewModel(host, new InlineUi());
        await page.LoadAsync(Ct);
        TaskCompletionSource<object> reply = host.Delay(GitHubMethods.AccessRead);
        Task reload = page.LoadAsync(Ct);
        Task<bool> edit = page.SetCapAsync(local: false, "none", Ct);
        Assert.False(edit.IsCompleted);
        reply.SetResult(new GitHubAccessBody("read", []));
        await reload;
        Assert.True(await edit);
        Assert.Equal("read", page.Access!.Default);
        Assert.Equal("read", Assert.IsType<GitHubAccessBody>(Assert.Single(host.Calls.Sent, static call => string.Equals(call.Method, GitHubMethods.AccessSet, StringComparison.Ordinal)).Body).Default);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task An_old_search_can_neither_replace_new_results_nor_report_a_stale_error(bool fail)
    {
        var host = MakeHost();
        var page = new GitHubConnectionViewModel(host, new InlineUi());
        await page.LoadAsync(Ct);
        TaskCompletionSource<object> reply = host.Delay(GitHubMethods.ReposList);
        Task first = page.SearchAsync("old", Ct);
        await page.SearchAsync("repo-04", Ct);
        if (fail)
        {
            reply.SetException(new HostCallException("AG1-TEST-001", "Old refusal"));
        }
        else
        {
            reply.SetResult(new GitHubReposBody([], [], 0, 1, 1, "2026-12-03T14:00:00Z"));
        }

        await first;
        Assert.Equal("repo-04", page.Query);
        Assert.Equal(3, page.Repositories.Count);
        Assert.DoesNotContain("Old refusal", page.Note, StringComparison.Ordinal);
    }

    private static DelayedSettingsCalls MakeHost(bool connected = true)
    {
        var host = new DelayedSettingsCalls();
        var gitHub = new GitHubSamples();
        if (!connected)
        {
            gitHub.Status = GitHubSamples.NotConnected(app: true, cli: true);
        }

        gitHub.Install(host.Calls);
        return host;
    }
}
