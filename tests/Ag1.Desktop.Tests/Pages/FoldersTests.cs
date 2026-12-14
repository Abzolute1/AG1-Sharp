using Ag1.Contracts.Ipc;
using Ag1.Desktop.Presentation.Pages;
using Ag1.Desktop.Tests.Support;
using Ag1.Domain.Ids;

namespace Ag1.Desktop.Tests.Pages;

/// <summary>
/// Folders and tools, and Connections → Web search, against a scripted Host (no container is started: the Host's grant is scripted, so the
/// real grant through Windows is not proven here): folders listed, granted with progress in words and revoked; toolchains allowed and
/// removed; empty and failed states; a window that is not the owner's changing nothing; and the web search page's plain facts.
/// </summary>
public sealed class FoldersTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static SampleSettingsCalls Host(bool owner = true)
    {
        var host = new SampleSettingsCalls(owner);
        FolderSamples.Install(host);
        return host;
    }

    [Fact]
    public async Task The_folders_are_listed_granted_with_progress_in_words_and_revoked_each_through_the_host()
    {
        SampleSettingsCalls host = Host();
        var page = new FoldersViewModel(host, new InlineUi());
        await page.LoadAsync(Ct);
        Assert.True(page.IsReady);
        Assert.Equal(["my-app", "Notes"], page.Workspaces.Select(static row => row.Name), StringComparer.Ordinal);
        Assert.All(page.Workspaces, static row => Assert.True(row.CanRevoke));

        await page.GrantAsync("   ", Ct);
        Assert.DoesNotContain(host.Sent, static sent => string.Equals(sent.Method, UiMethods.WorkspaceGrant, StringComparison.Ordinal));

        await page.GrantAsync(@"C:\Users\Owner\code\site", Ct);
        Assert.Contains((UiMethods.WorkspaceGrant, (object)new WorkspaceGrantBody(@"C:\Users\Owner\code\site")), host.Sent);
        Assert.Equal(["my-app", "Notes", "site"], page.Workspaces.Select(static row => row.Name), StringComparer.Ordinal);
        Assert.Equal(("site was granted. New sessions can work in it.", false, string.Empty), (page.Note, page.IsGranting, page.Progress));

        await page.RevokeAsync(page.Workspaces[0], Ct);
        Assert.Contains((UiMethods.WorkspaceRevoke, (object)new WorkspaceRefBody(FolderSamples.Folders[0].WorkspaceId)), host.Sent);
        Assert.Equal(["Notes", "site"], page.Workspaces.Select(static row => row.Name), StringComparer.Ordinal);
        Assert.Equal("my-app was revoked. The agent can no longer reach it.", page.Note);

        Assert.Equal("Giving access: 1,204 of 5,000 files and folders", FoldersViewModel.Words(new WorkspaceGrantProgressBody(new WorkspaceId(1), "propagating", 1204, 5000)));
        Assert.Equal("Looking through the folder…", FoldersViewModel.Words(new WorkspaceGrantProgressBody(new WorkspaceId(1), "surveying", 0, 0)));
        Assert.Equal(string.Empty, FoldersViewModel.Words(new WorkspaceGrantProgressBody(new WorkspaceId(1), "done", 5000, 5000)));
    }

    [Fact]
    public async Task No_folder_is_the_empty_state_a_refused_grant_says_why_and_a_failed_read_says_why()
    {
        SampleSettingsCalls host = Host();
        _ = host.On<EmptyBody, WorkspaceListBody>(UiMethods.WorkspaceList, _ => new WorkspaceListBody([]))
            .Refuse(UiMethods.WorkspaceGrant, "Windows has no room left to start another sandboxed process");
        var page = new FoldersViewModel(host, new InlineUi());
        await page.LoadAsync(Ct);
        Assert.True(page.IsEmpty);

        await page.GrantAsync(@"C:\work", Ct);
        Assert.Equal(("Windows has no room left to start another sandboxed process.", false), (page.Note, page.IsGranting));
        Assert.True(page.IsEmpty);

        _ = host.Refuse(UiMethods.WorkspaceList, "The journal could not be read");
        var failed = new FoldersViewModel(host, new InlineUi());
        await failed.LoadAsync(Ct);
        Assert.Equal((true, "The journal could not be read."), (failed.IsFailed, failed.Problem));
    }

    [Fact]
    public async Task Toolchains_are_found_allowed_and_removed_and_one_that_cannot_be_allowed_says_why()
    {
        SampleSettingsCalls host = Host();
        var page = new ToolchainsViewModel(host, new InlineUi());
        await page.LoadAsync(Ct);

        Assert.Equal([".NET SDK", "Node.js", "Python", "Git", "protoc"], page.Rows.Select(static row => row.Title), StringComparer.Ordinal);
        Assert.Equal(["Remove", "Allow", "Allow", string.Empty, "Remove"], page.Rows.Select(static row => row.Action), StringComparer.Ordinal);
        Assert.StartsWith("It lies inside your Documents folder", page.Rows[3].Detail, StringComparison.Ordinal);

        await page.ToggleAsync(page.Rows[1], Ct);
        Assert.Contains((UiMethods.ToolchainGrant, (object)new ToolchainPathBody(@"C:\Program Files\nodejs")), host.Sent);
        Assert.Equal(("Node.js was allowed. Commands in new sessions can run it.", "Remove"), (page.Note, page.Rows[1].Action));

        await page.ToggleAsync(page.Rows[0], Ct);
        Assert.Equal((".NET SDK was removed. Commands can no longer run it.", "Allow"), (page.Note, page.Rows[0].Action));

        await page.ToggleAsync(page.Rows[3], Ct);
        Assert.DoesNotContain(host.Sent, static sent => string.Equals(sent.Method, UiMethods.ToolchainGrant, StringComparison.Ordinal) && string.Equals(((ToolchainPathBody)sent.Body).Path, @"C:\Users\Owner\Documents", StringComparison.Ordinal));

        _ = host.Refuse(UiMethods.ToolchainGrant, "You answered no");
        await page.ToggleAsync(page.Rows[2], Ct);
        Assert.Equal(("You answered no.", "Allow"), (page.Note, page.Rows[2].Action));
    }

    [Fact]
    public async Task A_window_that_is_not_the_owners_shows_folders_and_toolchains_and_changes_nothing()
    {
        SampleSettingsCalls host = Host(owner: false);
        var folders = new FoldersViewModel(host, new InlineUi());
        var toolchains = new ToolchainsViewModel(host, new InlineUi());
        await folders.LoadAsync(Ct);
        await toolchains.LoadAsync(Ct);

        await folders.GrantAsync(@"C:\work", Ct);
        await folders.RevokeAsync(folders.Workspaces[0], Ct);
        await toolchains.ToggleAsync(toolchains.Rows[1], Ct);

        Assert.All(folders.Workspaces, static row => Assert.False(row.CanRevoke));
        Assert.All(toolchains.Rows, static row => Assert.False(row.CanChange));
        Assert.Equal("Only the owner's window can grant or revoke a folder. This window shows them.", folders.ReadOnlyWords);
        Assert.Equal("Only the owner's window can allow or remove a toolchain. This window shows them.", toolchains.ReadOnlyWords);
        Assert.Equal([UiMethods.WorkspaceList, UiMethods.ToolchainDetect, UiMethods.ToolchainList], host.Sent.Select(static sent => sent.Method), StringComparer.Ordinal);
    }

    [Fact]
    public void Web_search_says_what_it_uses_and_that_nothing_needs_setting_up()
    {
        Assert.Contains("Nothing needs setting up", WebSearchFacts.Lead, StringComparison.Ordinal);
        Assert.Equal(["Searches with", "Reads pages", "Site icons"], WebSearchFacts.Uses.Select(static use => use.Key), StringComparer.Ordinal);
        Assert.StartsWith("DuckDuckGo", WebSearchFacts.Uses[0].Value, StringComparison.Ordinal);
        Assert.All(WebSearchFacts.Uses, static use => Assert.EndsWith(".", use.Value, StringComparison.Ordinal));
    }
}
