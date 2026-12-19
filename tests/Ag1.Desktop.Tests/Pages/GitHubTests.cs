using Ag1.Contracts.Ipc;
using Ag1.Desktop.Presentation.Pages;
using Ag1.Desktop.Tests.Support;

namespace Ag1.Desktop.Tests.Pages;

/// <summary>
/// Connections → GitHub against a scripted vault: a kept token reads "Connected" with Replace and Remove; none, "Not connected" with Add
/// token; a token is sent trimmed once under GitHub's own name with its bytes cleared, a short one never; refusals in plain words; and a
/// window that is not the owner's changing nothing.
/// </summary>
public sealed class GitHubTests
{
    private const string Canary = "github_pat_canary_0123456789";

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static (GitHubViewModel Page, SampleSettingsCalls Host) Make(bool kept, bool owner = true)
    {
        var host = new SampleSettingsCalls(owner);
        ConnectionSamples.Install(host, gitHubKept: kept);
        return (new GitHubViewModel(host, new InlineUi()), host);
    }

    [Fact]
    public async Task Replacing_a_token_refreshes_the_account_and_disconnect_clears_the_panel_without_a_second_delete()
    {
        (GitHubViewModel token, SampleSettingsCalls host) = Make(kept: true);
        var account = new GitHubConnectionViewModel(host, new InlineUi());
        account.Disconnected += (_, _) => token.Disconnected();
        int changes = 0;
        token.TokenChanged += (_, _) => changes++;
        await token.LoadAsync(Ct);
        await account.LoadAsync(Ct);
        Assert.Equal(0, changes);
        Assert.True(await token.SaveAsync(Canary, Ct));
        Assert.Equal(1, changes);

        token.Toggle();
        Assert.True(await account.DisconnectAsync(Ct));
        Assert.False(token.Present);
        Assert.False(token.IsAdding);
        Assert.Null(token.Fingerprint);
        Assert.Equal(1, changes);
        Assert.DoesNotContain(host.Sent, static sent => string.Equals(sent.Method, UiMethods.SecretDelete, StringComparison.Ordinal));
        await token.LoadAsync(Ct);
        Assert.False(token.Present);
    }

    [Fact]
    public async Task A_kept_token_reads_Connected_and_none_reads_Not_connected()
    {
        (GitHubViewModel connected, SampleSettingsCalls host) = Make(kept: true);
        await connected.LoadAsync(Ct);
        Assert.Equal((true, true, "Connected", ConnectionSamples.GitHubFingerprint), (connected.IsReady, connected.Present, connected.StateLine, connected.Fingerprint));
        Assert.Equal((UiMethods.SecretStatus, (object)new SecretRefBody("provider", "github")), Assert.Single(host.Sent));

        (GitHubViewModel absent, _) = Make(kept: false);
        await absent.LoadAsync(Ct);
        Assert.Equal((true, false, "Not connected", (string?)null), (absent.IsReady, absent.Present, absent.StateLine, absent.Fingerprint));
        Assert.Equal("https://github.com/settings/tokens", GitHubViewModel.TokenPage.AbsoluteUri);
    }

    [Fact]
    public async Task A_token_is_sent_once_trimmed_under_githubs_name_its_bytes_cleared_and_a_short_one_never()
    {
        (GitHubViewModel page, SampleSettingsCalls host) = Make(kept: false);
        await page.LoadAsync(Ct);
        page.Toggle();
        Assert.True(page.IsAdding);

        Assert.False(await page.SaveAsync("   ", Ct));
        Assert.Equal("Paste a token first.", page.Note);
        Assert.False(await page.SaveAsync(" 1234567 ", Ct));
        Assert.Equal("A token is at least 8 characters. Nothing was saved.", page.Note);
        Assert.DoesNotContain(host.Sent, static sent => string.Equals(sent.Method, UiMethods.SecretSet, StringComparison.Ordinal));

        Assert.True(await page.SaveAsync("\t" + Canary + "\r\n", Ct));

        var set = (SecretSetBody)host.Sent.Single(static sent => string.Equals(sent.Method, UiMethods.SecretSet, StringComparison.Ordinal)).Body;
        Assert.True(set.CheckGitHub);
        Assert.Equal(("provider", "github", Canary.Length), (set.Kind, set.Name, set.ValueBase64.Length));
        Assert.All(set.ValueBase64.ToArray(), static b => Assert.Equal(0, b));
        Assert.Equal((true, "Connected", false, false), (page.Present, page.StateLine, page.IsAdding, page.IsBusy));
        Assert.Equal("Saved. Sessions you start from now on can use GitHub.", page.Note);
    }

    [Fact]
    public async Task Remove_goes_to_the_host_which_asks_and_a_refusal_changes_nothing()
    {
        (GitHubViewModel page, SampleSettingsCalls host) = Make(kept: true);
        await page.LoadAsync(Ct);

        _ = host.Refuse(UiMethods.SecretDelete, "You answered no");
        await page.RemoveAsync(Ct);
        Assert.Equal((true, "You answered no."), (page.Present, page.Note));

        ConnectionSamples.Install(host, gitHubKept: true);
        await page.RemoveAsync(Ct);
        Assert.Equal((false, "Not connected"), (page.Present, page.StateLine));
        Assert.Equal("Removed. Sessions you start from now on cannot use GitHub.", page.Note);
    }

    [Fact]
    public async Task A_window_that_is_not_the_owners_shows_the_state_and_sends_nothing_more()
    {
        (GitHubViewModel page, SampleSettingsCalls host) = Make(kept: true, owner: false);
        await page.LoadAsync(Ct);

        page.Toggle();
        Assert.False(await page.SaveAsync(Canary, Ct));
        await page.RemoveAsync(Ct);

        Assert.Equal((false, false, true), (page.CanChange, page.IsAdding, page.Present));
        Assert.StartsWith("Only the owner's window can add, replace or remove the token.", page.ReadOnlyWords, StringComparison.Ordinal);
        Assert.Equal([UiMethods.SecretStatus], host.Sent.Select(static sent => sent.Method), StringComparer.Ordinal);
    }
}
