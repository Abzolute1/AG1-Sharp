using Ag1.Contracts.Ipc;
using Ag1.Desktop.Presentation.Pages;
using Ag1.Desktop.Tests.Support;

namespace Ag1.Desktop.Tests.Pages;

public sealed class McpSelectionTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static async Task<(McpServersViewModel Page, SampleSettingsCalls Host)> MakeAsync()
    {
        var host = new SampleSettingsCalls();
        ConnectionSamples.Install(host);
        var page = new McpServersViewModel(host, new InlineUi());
        await page.LoadAsync(Ct);
        return (page, host);
    }

    [Fact]
    public async Task Refresh_follows_a_grant_after_reordering_and_never_substitutes_a_different_folder()
    {
        (McpServersViewModel page, SampleSettingsCalls host) = await MakeAsync();
        McpServerRow row = page.Servers[0];
        row.FolderIndex = 1;
        WorkspaceInfoBody selected = page.Folders[1];
        WorkspaceInfoBody other = page.Folders[0];
        host.On<EmptyBody, WorkspaceListBody>(UiMethods.WorkspaceList, _ => new WorkspaceListBody([selected, other]));
        await page.LoadAsync(Ct);
        Assert.Equal(0, row.FolderIndex);
        await page.TestAsync(row, Ct);
        Assert.Equal(selected.WorkspaceId, Assert.IsType<McpTestBody>(host.Sent[^1].Body).WorkspaceId);
        Assert.NotNull(row.LastTest);

        host.On<EmptyBody, WorkspaceListBody>(UiMethods.WorkspaceList, _ => new WorkspaceListBody([other]));
        await page.LoadAsync(Ct);
        Assert.Equal(-1, row.FolderIndex);
        Assert.Null(row.LastTest);
        int sent = host.Sent.Count;
        await page.TestAsync(row, Ct);
        Assert.Equal(sent, host.Sent.Count);
        Assert.Contains("Choose a folder", row.TestProblem, StringComparison.Ordinal);
        row.FolderIndex = 0;
        Assert.Empty(row.TestProblem);
        await page.TestAsync(row, Ct);
        Assert.Equal(other.WorkspaceId, Assert.IsType<McpTestBody>(host.Sent[^1].Body).WorkspaceId);
    }

    [Fact]
    public async Task Two_folders_with_the_same_leaf_have_distinguishable_names()
    {
        (McpServersViewModel page, SampleSettingsCalls host) = await MakeAsync();
        WorkspaceInfoBody first = page.Folders[0] with { RootPath = @"C:\work\api" };
        WorkspaceInfoBody second = page.Folders[1] with { RootPath = @"C:\other\API" };
        host.On<EmptyBody, WorkspaceListBody>(UiMethods.WorkspaceList, _ => new WorkspaceListBody([first, second]));
        await page.LoadAsync(Ct);
        Assert.Equal([first.RootPath, second.RootPath], page.FolderNames, StringComparer.Ordinal);
        Assert.Same(page.FolderNames, page.FolderNames);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Results_for_the_previous_form_do_not_follow_the_next_program(bool failure)
    {
        (McpServersViewModel page, SampleSettingsCalls host) = await MakeAsync();
        page.ToggleForm();
        McpAddForm form = page.Form;
        (form.Name, form.Program, form.TestFolder) = ("notes", @"C:\tools\notes.exe", page.Folders[0].WorkspaceId);
        host.On<McpTestBody, McpTestResultBody>(UiMethods.McpTest, test =>
        {
            form.Program = @"C:\tools\another.exe";
            return failure ? throw new HostCallException("AG1-TEST-001", "Old refusal")
                : new McpTestResultBody(test.Server, true, "Old test", [], 1, 1, string.Empty);
        });

        await page.TestFormAsync([], Ct);
        Assert.Equal(@"C:\tools\another.exe", form.Program);
        Assert.False(form.IsTesting);
        Assert.Null(form.LastTest);
        Assert.Empty(form.Problem);
    }

    [Fact]
    public async Task A_server_test_for_the_previous_grant_is_not_displayed_after_changing_folders()
    {
        (McpServersViewModel page, SampleSettingsCalls host) = await MakeAsync();
        McpServerRow row = page.Servers[0];
        host.On<McpTestBody, McpTestResultBody>(UiMethods.McpTest, test =>
        {
            row.FolderIndex = 1;
            return new McpTestResultBody(test.Server, true, "Old test", [], 1, 1, string.Empty);
        });

        await page.TestAsync(row, Ct);
        Assert.Equal(1, row.FolderIndex);
        Assert.False(row.IsTesting);
        Assert.Null(row.LastTest);
    }
}
