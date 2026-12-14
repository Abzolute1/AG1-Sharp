using System.Globalization;
using Ag1.Contracts.Events;
using Ag1.Contracts.Ipc;
using Ag1.Domain.Errors;
using Ag1.Domain.Ids;
using Ag1.Domain.Ports;
using Ag1.Domain.Primitives;
using Ag1.Kernel.Execution;
using Ag1.Kernel.Memory;
using Ag1.Kernel.Tests.Support;

namespace Ag1.Kernel.Tests.Executor;

/// <summary>
/// The owner's own hand on memory (owner memory of 2026-12-12): each write is the next version of the document, journaled as
/// <c>memory.written</c> on the policy stream with no operation and no question asked (journal schema 18); delete takes an entry out of the
/// document for good; the journal refuses an owner's write that names an operation and a session's write that removes an entry.
/// </summary>
public sealed class OwnerMemoryTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Each_owner_write_is_a_new_version_on_the_policy_stream_naming_no_operation()
    {
        await using KernelBench bench = await KernelBench.CreateAsync();
        OwnerMemory memory = OwnerPreferencesTests.Owner(bench);

        MemoryListBody added = await memory.AddAsync(new MemoryAddBody("  Prefers short answers.  "), Ct);
        string id = added.Changed!;
        MemoryListBody edited = await memory.EditAsync(new MemoryEditBody(id, Core: true), Ct);
        MemoryListBody archived = await memory.ArchiveAsync(new MemoryRefBody(id), restore: false, Ct);
        MemoryListBody restored = await memory.ArchiveAsync(new MemoryRefBody(id), restore: true, Ct);
        MemoryListBody deleted = await memory.DeleteAsync(new MemoryRefBody(id), Ct);

        Assert.Equal(("Prefers short answers.", "style", false, true, MemoryDocument.ByOwner), (added.Entries[0].Text, added.Entries[0].Kind, added.Entries[0].Core, added.Entries[0].Active, added.Entries[0].By));
        Assert.True(edited.Entries[0].Core);
        Assert.Equal((0, false), (archived.ActiveCount, archived.Entries[0].Active));
        Assert.Equal(1, restored.ActiveCount);
        Assert.Equal((5, 0), (deleted.Version, deleted.Entries.Count));

        MemoryWritten[] writes = [.. (await PolicyEventsAsync(bench)).OfType<MemoryWritten>()];
        Assert.Equal([1, 2, 3, 4, 5], writes.Select(static write => write.Version));
        Assert.All(writes, static write => Assert.Equal((MemoryScope.User, (OperationId?)null, (WorkspaceId?)null), (write.Scope, write.OperationId, write.WorkspaceId)));
        Assert.Equal(id, Assert.Single(writes[^1].Removed!).ToString());
        Assert.Empty(MemoryDocument.Decode(await ReceiptStore.ReadAsync(bench.Writer.Blobs, writes[^1].Digest, Ct)).Entries);
        Assert.True(bench.Journal.Verify().IsValid, bench.Journal.Verify().Detail);
    }

    [Fact]
    public async Task A_deleted_entry_cannot_be_restored_and_an_unknown_id_or_empty_text_is_refused_before_anything_is_written()
    {
        await using KernelBench bench = await KernelBench.CreateAsync();
        OwnerMemory memory = OwnerPreferencesTests.Owner(bench);
        string id = (await memory.AddAsync(new MemoryAddBody("Gone soon."), Ct)).Changed!;
        await memory.DeleteAsync(new MemoryRefBody(id), Ct);

        Ag1Exception restore = await Assert.ThrowsAsync<Ag1Exception>(() => memory.ArchiveAsync(new MemoryRefBody(id), restore: true, Ct));
        Ag1Exception empty = await Assert.ThrowsAsync<Ag1Exception>(() => memory.AddAsync(new MemoryAddBody("   "), Ct));
        Ag1Exception longText = await Assert.ThrowsAsync<Ag1Exception>(() => memory.AddAsync(new MemoryAddBody(new string('a', MemoryMethods.MostText + 1)), Ct));

        Assert.All([restore, empty, longText], static refused => Assert.Equal(ErrorCodes.ToolArgumentsInvalid, refused.Code));
        Assert.Equal(2, (await PolicyEventsAsync(bench)).OfType<MemoryWritten>().Count());
    }

    [Fact]
    public async Task The_41st_active_entry_is_refused_and_a_workspace_list_is_its_own()
    {
        await using KernelBench bench = await KernelBench.CreateAsync();
        OwnerMemory memory = OwnerPreferencesTests.Owner(bench);
        WorkspaceId workspace = WorkspaceId.New(bench.Journal.Ids);
        for (int n = 1; n <= MemoryMethods.MostActive; n++)
        {
            await memory.AddAsync(new MemoryAddBody(string.Create(CultureInfo.InvariantCulture, $"Preference {n}.")), Ct);
        }

        Ag1Exception full = await Assert.ThrowsAsync<Ag1Exception>(() => memory.AddAsync(new MemoryAddBody("One too many."), Ct));
        await memory.AddAsync(new MemoryAddBody("The build uses make.", workspace), Ct);

        Assert.Equal(ErrorCodes.ProjectionCapacity, full.Code);
        Assert.Equal(MemoryMethods.MostActive, (await memory.ListAsync(null, archived: true, Ct)).ActiveCount);
        MemoryEntryBody fact = Assert.Single((await memory.ListAsync(workspace, archived: true, Ct)).Entries);
        Assert.Equal(("The build uses make.", "fact"), (fact.Text, fact.Kind));
    }

    [Fact]
    public async Task The_journal_refuses_an_owner_write_naming_an_operation_and_a_session_write_that_removes()
    {
        await using KernelBench bench = await KernelBench.CreateAsync();
        BlobReference stored = await ReceiptStore.StoreAsync(bench.Writer.Blobs, MemoryDocument.Empty(MemoryScope.User, null).Encode());
        var named = new MemoryWritten(MemoryScope.User, 1, stored.Digest, 0, [MemoryId.New(bench.Journal.Ids)], [], [], OperationId: OperationId.New(bench.Journal.Ids));
        JournalException onPolicy = await Assert.ThrowsAsync<JournalException>(async () => await AppendAsync(bench, StreamId.Policy, named));

        Kernel.Sessions.SessionActor session = await bench.StartSessionAsync();
        var removing = named with { Added = [], Removed = [MemoryId.New(bench.Journal.Ids)] };
        JournalException onSession = await Assert.ThrowsAsync<JournalException>(async () => await AppendAsync(bench, StreamId.ForSession(session.SessionId), removing));

        Assert.Equal((ErrorCodes.PayloadInvalid, ErrorCodes.PayloadInvalid), (onPolicy.Code, onSession.Code));
    }

    private static async Task AppendAsync(KernelBench bench, StreamId stream, EventPayload payload)
    {
        StreamVersion version = await bench.Reader.GetStreamVersionAsync(stream, Ct);
        await bench.Writer.AppendAsync(new AppendBatch(stream, version, [EventRegistry.CreateEvent(EventId.New(bench.Journal.Ids), payload)]), Ct);
    }

    private static async Task<IReadOnlyList<EventPayload>> PolicyEventsAsync(KernelBench bench) =>
        [.. (await bench.Reader.ReadStreamAsync(StreamId.Policy, StreamVersion.Empty, 1_000, Ct)).Select(static stored => EventRegistry.Decode(stored.Type, stored.SchemaVersion, stored.Payload.Span))];
}
