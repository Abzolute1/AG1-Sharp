using Ag1.Contracts.Ipc;
using Ag1.Desktop.Presentation.Pages;
using Ag1.Desktop.Tests.Support;
using Ag1.Domain.Ids;

namespace Ag1.Desktop.Tests.Pages;

/// <summary>
/// Settings → Memories (owner memory of 2026-12-12): the page lists what the model is told about the owner, with when and by whom each
/// changed and how many of 40 are in use, and each granted folder's entries apart; it adds, edits, restores and, only after a second word,
/// deletes, each with exactly the Host method and body that change names, and reads the list again from the Host.
/// </summary>
public sealed class MemoriesPageTests
{
    private static readonly WorkspaceId Folder = WorkspaceId.Parse("wsp_0000000000000000000000000000000a");

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static MemoryEntryBody Entry(string id, string text, bool active = true, string? by = "owner") =>
        new(id, text, "style", false, active, "2026-12-12T10:00:00.0000000Z", by);

    private static readonly MemoryListBody Mine = new(4, 1, 40, [Entry("mem_a", "Answer briefly."), Entry("mem_b", "Use tabs.", active: false, by: "model")]);

    private static Task<ScriptedConnection> HostAsync(SessionSettingsBody? settings = null)
    {
        // The Host's switches as it holds them: a change sets what it names and keeps the other.
        SessionSettingsBody held = settings ?? new SessionSettingsBody(4, 4);
        return ScriptedConnection.OpenAsync(script => script
        .Answer<SessionSettingsReadBody, SessionSettingsBody>(AgentMethods.Read, _ => Task.FromResult(held))
        .Answer<SessionSettingsSetBody, SessionSettingsBody>(AgentMethods.Set, set => Task.FromResult(held = held with
        {
            OwnerMemory = set.OwnerMemory is { } owner ? (owner ? null : false) : held.OwnerMemory,
            FolderMemory = set.FolderMemory is { } folders ? (folders ? null : false) : held.FolderMemory,
        }))
        .Answer(MemoryMethods.Archive, Mine)
        .Answer<MemoryScopeBody, MemoryListBody>(MemoryMethods.List, scope => Task.FromResult(scope.WorkspaceId is null
            ? Mine
            : new MemoryListBody(1, 1, 40, [Entry("mem_w", "Build with make.", by: "model")], scope.WorkspaceId)))
        .Answer(UiMethods.WorkspaceList, new WorkspaceListBody([new WorkspaceInfoBody(Folder, "D:\\code\\app")]))
        .Answer(MemoryMethods.Add, Mine with { Changed = "mem_c" })
        .Answer(MemoryMethods.Edit, Mine)
        .Answer(MemoryMethods.Restore, Mine)
        .Answer(MemoryMethods.Delete, Mine));
    }

    [Fact]
    public async Task The_page_lists_the_entries_about_the_owner_with_who_wrote_them_and_each_folders_apart()
    {
        await using ScriptedConnection host = await HostAsync();
        var ui = new InlineUi();
        var page = new MemoriesViewModel(new HostSettingsCalls(host.Connection), ui);

        await page.LoadAsync(Ct);

        Assert.True(page.IsReady);
        Assert.Equal("1 of 40", page.Count);
        Assert.Equal(new MemoryScopeBody(Archived: true), host.Bodies<MemoryScopeBody>(MemoryMethods.List)[0]);
        MemoryEntryRow[] rows = ui.Read(() => page.Entries.ToArray());
        Assert.Equal(("mem_a", true, "Changed " + MemoryEntryRow.When("2026-12-12T10:00:00.0000000Z") + ", by you"), (rows[0].Id, rows[0].IsActive, rows[0].Line));
        Assert.Equal((false, true), (rows[1].IsActive, rows[1].Line.EndsWith("by a model, with your approval. Off: not given to the model", StringComparison.Ordinal)));
        FolderMemories folder = ui.Read(() => Assert.Single(page.Folders));
        Assert.Equal(("D:\\code\\app", "Build with make.", Folder), (folder.RootPath, Assert.Single(folder.Entries).Text, folder.Entries[0].WorkspaceId));
        // A folder's entry a model wrote asked nobody, and is not said to have been approved.
        Assert.EndsWith(", by a model", folder.Entries[0].Line, StringComparison.Ordinal);
        Assert.Contains("given to the model with each message", MemoriesViewModel.GivenLine, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Add_edit_and_turning_an_entry_on_send_exactly_their_bodies_and_read_the_list_again()
    {
        await using ScriptedConnection host = await HostAsync();
        var ui = new InlineUi();
        var page = new MemoriesViewModel(new HostSettingsCalls(host.Connection), ui);
        await page.LoadAsync(Ct);
        MemoryEntryRow[] rows = ui.Read(() => page.Entries.ToArray());

        Assert.False(await page.AddAsync("   ", Ct));
        Assert.True(await page.AddAsync("  Say when unsure. ", Ct));
        page.Edit(rows[0]);
        Assert.Equal("mem_a", page.Editing);
        Assert.True(await page.EditAsync(rows[0], "Answer briefly, in British English.", Ct));
        Assert.Null(page.Editing);
        Assert.False(await page.TurnOnAsync(rows[0], Ct));
        Assert.True(await page.TurnOnAsync(rows[1], Ct));

        Assert.Equal(new MemoryAddBody("Say when unsure."), Assert.Single(host.Bodies<MemoryAddBody>(MemoryMethods.Add)));
        Assert.Equal(new MemoryEditBody("mem_a", "Answer briefly, in British English."), Assert.Single(host.Bodies<MemoryEditBody>(MemoryMethods.Edit)));
        Assert.Equal(new MemoryRefBody("mem_b"), Assert.Single(host.Bodies<MemoryRefBody>(MemoryMethods.Restore)));
        Assert.Equal(4, host.Count(UiMethods.WorkspaceList));
        Assert.Equal("Turned on: the model is given it from your next message", page.Note);
    }

    [Fact]
    public async Task Delete_asks_a_second_time_in_the_row_and_only_then_deletes_a_folders_entry_from_its_own_list()
    {
        await using ScriptedConnection host = await HostAsync();
        var ui = new InlineUi();
        var page = new MemoriesViewModel(new HostSettingsCalls(host.Connection), ui);
        await page.LoadAsync(Ct);
        MemoryEntryRow folders = ui.Read(() => page.Folders[0].Entries[0]);
        MemoryEntryRow mine = ui.Read(() => page.Entries[0]);

        Assert.False(await page.DeleteAsync(folders, Ct));
        Assert.Equal(("mem_w", 0), (page.Confirming, host.Count(MemoryMethods.Delete)));
        page.Keep();
        Assert.False(await page.DeleteAsync(mine, Ct));
        Assert.False(await page.DeleteAsync(folders, Ct));
        Assert.Equal(("mem_w", 0), (page.Confirming, host.Count(MemoryMethods.Delete)));
        Assert.True(await page.DeleteAsync(folders, Ct));

        Assert.Equal(new MemoryRefBody("mem_w", Folder), Assert.Single(host.Bodies<MemoryRefBody>(MemoryMethods.Delete)));
        Assert.Null(page.Confirming);
        Assert.Equal("Deleted for good", page.Note);
        Assert.Contains("journal's history still holds", MemoryMethods.DeleteNote, StringComparison.Ordinal);
    }

    [Fact]
    public async Task An_entry_is_turned_off_and_on_as_archive_and_restore_and_only_from_the_state_it_is_in()
    {
        await using ScriptedConnection host = await HostAsync();
        var ui = new InlineUi();
        var page = new MemoriesViewModel(new HostSettingsCalls(host.Connection), ui);
        await page.LoadAsync(Ct);
        MemoryEntryRow[] rows = ui.Read(() => page.Entries.ToArray());

        Assert.False(await page.TurnOffAsync(rows[1], Ct));
        Assert.True(await page.TurnOffAsync(rows[0], Ct));

        Assert.Equal(new MemoryRefBody("mem_a"), Assert.Single(host.Bodies<MemoryRefBody>(MemoryMethods.Archive)));
        Assert.Equal("Turned off: the model is not given it from your next message", page.Note);
    }

    [Fact]
    public async Task The_switches_show_what_the_Host_holds_save_at_once_and_follow_another_windows_change()
    {
        await using ScriptedConnection host = await HostAsync(new SessionSettingsBody(4, 4, FolderMemory: false));
        var ui = new InlineUi();
        var page = new MemoriesViewModel(new HostSettingsCalls(host.Connection), ui);
        await page.LoadAsync(Ct);
        Assert.Equal((true, false), (page.OwnerOn, page.FoldersOn));

        Assert.True(await page.SwitchAsync(folders: false, on: false, Ct));
        Assert.False(page.OwnerOn);
        Assert.True(await page.SwitchAsync(folders: true, on: true, Ct));
        Assert.True(page.FoldersOn);
        Assert.True(await page.SwitchAsync(folders: true, on: true, Ct));

        Assert.Equal([new SessionSettingsSetBody(OwnerMemory: false), new SessionSettingsSetBody(FolderMemory: true)], host.Bodies<SessionSettingsSetBody>(AgentMethods.Set));
        page.OnEvent(new Envelope(EnvelopeKind.Event, 0, AgentMethods.Changed, IpcBody.Encode(new SessionSettingsBody(4, 4))));
        Assert.True(page.OwnerOn);
        page.OnEvent(new Envelope(EnvelopeKind.Event, 0, AgentMethods.Changed, IpcBody.Encode(new SessionSettingsBody(4, 4, Ag1.Domain.Ids.SessionId.Parse("ses_0000000000000000000000000000000e"), OwnerMemory: false))));
        Assert.True(page.OwnerOn);

        // The page's line is true in both states: while off it says no entry is given.
        Assert.Contains("that is on is given to the model with each message", MemoriesViewModel.GivenLine, StringComparison.Ordinal);
        Assert.Contains("none of these is given to any model", MemoriesViewModel.OffLine, StringComparison.Ordinal);
    }
}
