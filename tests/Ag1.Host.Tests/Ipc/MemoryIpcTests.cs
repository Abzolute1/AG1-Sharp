using Ag1.Contracts.Ipc;
using Ag1.Domain.Errors;
using Ag1.Domain.Ids;
using Ag1.Domain.Ports;
using Ag1.Host.Tests.Support;

namespace Ag1.Host.Tests.Ipc;

/// <summary>
/// The owner's memory methods over the pipe (owner memory of 2026-12-12): the owner lists, adds, edits, archives, restores and deletes the
/// entries about them and a workspace's, and is asked nothing; an automation connection is refused every one of them with the role's code,
/// reading included, since the list is the owner's standing instructions.
/// </summary>
public sealed class MemoryIpcTests
{
    [Fact]
    public async Task The_owner_keeps_the_entries_about_them_and_a_workspaces_and_automation_may_not_even_read_them()
    {
        await using HostBench bench = await HostBench.StartAsync();
        TestClient owner = await bench.ConnectAsync();
        TestClient automation = await bench.ConnectAsync(IpcProtocol.AutomationRole);
        WorkspaceId workspace = WorkspaceId.New(new UuidV7IdSource(TimeProvider.System));

        MemoryListBody added = await owner.CallAsync<MemoryAddBody, MemoryListBody>(MemoryMethods.Add, new MemoryAddBody("Answer in British English."));
        string id = added.Changed!;
        MemoryListBody edited = await owner.CallAsync<MemoryEditBody, MemoryListBody>(MemoryMethods.Edit, new MemoryEditBody(id, "Answer in British English, briefly.", Core: true));
        MemoryListBody archived = await owner.CallAsync<MemoryRefBody, MemoryListBody>(MemoryMethods.Archive, new MemoryRefBody(id));
        MemoryListBody active = await owner.CallAsync<MemoryScopeBody, MemoryListBody>(MemoryMethods.List, new MemoryScopeBody(Archived: false));
        MemoryListBody restored = await owner.CallAsync<MemoryRefBody, MemoryListBody>(MemoryMethods.Restore, new MemoryRefBody(id));
        await owner.CallAsync<MemoryAddBody, MemoryListBody>(MemoryMethods.Add, new MemoryAddBody("Tests run with make test.", workspace));
        MemoryListBody folder = await owner.CallAsync<MemoryScopeBody, MemoryListBody>(MemoryMethods.List, new MemoryScopeBody(workspace));
        MemoryListBody deleted = await owner.CallAsync<MemoryRefBody, MemoryListBody>(MemoryMethods.Delete, new MemoryRefBody(id));
        HostCallException unknown = await Assert.ThrowsAsync<HostCallException>(() => owner.CallAsync<MemoryRefBody, MemoryListBody>(MemoryMethods.Restore, new MemoryRefBody(id)));

        Assert.Equal(("Answer in British English.", "owner", true), (added.Entries[0].Text, added.Entries[0].By, added.Entries[0].Active));
        Assert.Equal(("Answer in British English, briefly.", true), (edited.Entries[0].Text, edited.Entries[0].Core));
        Assert.Equal((0, 0), (archived.ActiveCount, active.Entries.Count));
        Assert.Equal((1, MemoryMethods.MostActive), (restored.ActiveCount, restored.MostActive));
        Assert.Equal(("Tests run with make test.", workspace), (Assert.Single(folder.Entries).Text, folder.WorkspaceId));
        Assert.Empty(deleted.Entries);
        Assert.Equal(ErrorCodes.ToolArgumentsInvalid.Value, unknown.Code);

        foreach (string method in MemoryMethods.All)
        {
            HostCallException refused = await Assert.ThrowsAsync<HostCallException>(() => automation.CallAsync<MemoryScopeBody, MemoryListBody>(method, new MemoryScopeBody()));
            Assert.Equal(ErrorCodes.RoleNotPermitted.Value, refused.Code);
        }
    }
}
