using Ag1.Contracts.Events;
using Ag1.Contracts.Ipc;
using Ag1.Domain.Errors;
using Ag1.Domain.Ids;
using Ag1.Domain.Ports;
using Ag1.Domain.Primitives;
using Ag1.Kernel.Execution;

namespace Ag1.Kernel.Memory;

/// <summary>
/// The owner's own hand on the memory documents (owner memory of 2026-12-12): list, add, edit, archive, restore and delete, for the
/// document about the owner or a workspace's. A write makes the next version of the document as the model's writes do, and journals it as
/// <c>memory.written</c> on the policy stream, naming no operation (journal schema 18): only the owner's connection reaches it, so it asks
/// nobody. Delete takes the entry out of the document for good; the journal's earlier versions keep it, since the journal is never
/// rewritten (<see cref="MemoryMethods.DeleteNote"/>).
/// </summary>
public sealed class OwnerMemory
{
    private const int Attempts = 3;

    private readonly IJournalWriter _writer;
    private readonly IJournalReader _reader;
    private readonly IBlobStore _blobs;
    private readonly TimeProvider _time;
    private readonly IIdSource _ids;

    public OwnerMemory(IJournalWriter writer, IJournalReader reader, IBlobStore blobs, TimeProvider time, IIdSource ids)
    {
        _writer = writer;
        _reader = reader;
        _blobs = blobs;
        _time = time;
        _ids = ids;
    }

    /// <summary>The entries of one document, active first, then archived unless <paramref name="archived"/> is false.</summary>
    public async Task<MemoryListBody> ListAsync(WorkspaceId? workspace, bool archived, CancellationToken cancellationToken)
    {
        (MemoryDocument document, _) = await LoadAsync(workspace, cancellationToken).ConfigureAwait(false);
        return Listed(document, workspace, archived, changed: null);
    }

    /// <summary>Adds an entry, active at once, written by the owner.</summary>
    public Task<MemoryListBody> AddAsync(MemoryAddBody body, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(body);
        string text = Valid(body.Text);
        return ChangeAsync(body.WorkspaceId, (document, now) =>
        {
            var added = new MemoryEntry(MemoryId.New(_ids), Kind(body.WorkspaceId), text, body.Core == true, null, [], Active: true, now, now, MemoryDocument.ByOwner);
            return ([.. document.Entries, added], added.Id, Change.Added);
        }, cancellationToken);
    }

    /// <summary>Changes an entry's text, its priority or both; an archived entry may be edited too.</summary>
    public Task<MemoryListBody> EditAsync(MemoryEditBody body, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(body);
        string? text = body.Text is null ? null : Valid(body.Text);
        if (text is null && body.Core is null)
        {
            throw Refused("An edit changes the text, the priority or both.");
        }

        return ChangeAsync(body.WorkspaceId, (document, now) =>
        {
            MemoryEntry before = Find(document, body.Id);
            MemoryEntry after = before with { Text = text ?? before.Text, Core = body.Core ?? before.Core, UpdatedUtc = now, By = text is null ? before.By : MemoryDocument.ByOwner };
            return (Replace(document, before, after), before.Id, Change.Updated);
        }, cancellationToken);
    }

    /// <summary>Archives an active entry, or with <paramref name="restore"/> brings an archived one back.</summary>
    public Task<MemoryListBody> ArchiveAsync(MemoryRefBody body, bool restore, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(body);
        return ChangeAsync(body.WorkspaceId, (document, now) =>
        {
            MemoryEntry before = Find(document, body.Id);
            if (before.Active == restore)
            {
                throw Refused($"The entry {before.Id} is {(before.Active ? "active" : "archived")} already.");
            }

            return (Replace(document, before, before with { Active = restore, UpdatedUtc = now }), before.Id, restore ? Change.Updated : Change.Archived);
        }, cancellationToken);
    }

    /// <summary>Takes an entry out of the document for good, active or archived.</summary>
    public Task<MemoryListBody> DeleteAsync(MemoryRefBody body, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(body);
        return ChangeAsync(body.WorkspaceId, (document, _) =>
        {
            MemoryEntry gone = Find(document, body.Id);
            return ([.. document.Entries.Where(entry => entry.Id != gone.Id)], gone.Id, Change.Removed);
        }, cancellationToken);
    }

    private enum Change
    {
        Added,
        Updated,
        Archived,
        Removed,
    }

    private async Task<MemoryListBody> ChangeAsync(WorkspaceId? workspace, Func<MemoryDocument, string, (IReadOnlyList<MemoryEntry> Entries, MemoryId Changed, Change How)> change, CancellationToken cancellationToken)
    {
        for (int attempt = 1; ; attempt++)
        {
            (MemoryDocument current, MemoryHead? head) = await LoadAsync(workspace, cancellationToken).ConfigureAwait(false);
            (IReadOnlyList<MemoryEntry> entries, MemoryId changed, Change how) = change(current, MemoryDocument.Stamp(_time.GetUtcNow()));
            MemoryDocument next = current with { Version = current.Version + 1, Entries = entries };
            int active = next.Active.Count();
            if (active > MemoryMethods.MostActive)
            {
                throw new Ag1Exception(ErrorCodes.ProjectionCapacity, $"This list holds at most {MemoryMethods.MostActive} active entries; archive or delete one first.");
            }

            BlobReference stored = await ReceiptStore.StoreAsync(_blobs, next.Encode()).ConfigureAwait(false);
            var written = new MemoryWritten(
                current.Scope,
                next.Version,
                stored.Digest,
                active,
                how == Change.Added ? [changed] : [],
                how == Change.Updated ? [changed] : [],
                how == Change.Archived ? [changed] : [],
                workspace,
                head?.Digest,
                OperationId: null,
                Removed: how == Change.Removed ? [changed] : null);
            StreamVersion version = await _reader.GetStreamVersionAsync(StreamId.Policy, cancellationToken).ConfigureAwait(false);
            try
            {
                await _writer.AppendAsync(new AppendBatch(StreamId.Policy, version, [EventRegistry.CreateEvent(EventId.New(_ids), written)]), cancellationToken).ConfigureAwait(false);
                return Listed(next, workspace, archived: true, changed.ToString());
            }
            catch (JournalException conflict) when (conflict.Code == ErrorCodes.ConcurrencyConflict && attempt < Attempts)
            {
                // A session or another policy change wrote first: read the document again and make the change on what it is now.
            }
        }
    }

    private Task<(MemoryDocument Document, MemoryHead? Head)> LoadAsync(WorkspaceId? workspace, CancellationToken cancellationToken) =>
        MemoryStore.LoadAsync(_reader, _blobs, workspace is null ? MemoryScope.User : MemoryScope.Workspace, workspace ?? default, cancellationToken);

    private static MemoryListBody Listed(MemoryDocument document, WorkspaceId? workspace, bool archived, string? changed) => new(
        document.Version,
        document.Active.Count(),
        MemoryMethods.MostActive,
        [.. document.Active.Concat(archived ? document.Entries.Where(static entry => !entry.Active) : []).Select(static entry =>
            new MemoryEntryBody(entry.Id.ToString(), entry.Text, entry.Kind, entry.Core, entry.Active, entry.UpdatedUtc, entry.By))],
        workspace,
        changed);

    /// <summary>What the owner writes about themselves is a preference (style); about a workspace, a fact.</summary>
    private static string Kind(WorkspaceId? workspace) => workspace is null ? "style" : "fact";

    private static IReadOnlyList<MemoryEntry> Replace(MemoryDocument document, MemoryEntry before, MemoryEntry after) =>
        [.. document.Entries.Select(entry => ReferenceEquals(entry, before) ? after : entry)];

    private static MemoryEntry Find(MemoryDocument document, string id) =>
        MemoryId.TryParse(id, out MemoryId parsed) && document.Entries.FirstOrDefault(entry => entry.Id == parsed) is { } found
            ? found
            : throw Refused($"This list has no entry {id}.");

    /// <summary>The text as it is kept: trimmed, 1 to 400 characters.</summary>
    private static string Valid(string text)
    {
        string kept = (text ?? string.Empty).Trim();
        return kept.Length is 0 or > MemoryMethods.MostText
            ? throw Refused($"An entry's text is 1 to {MemoryMethods.MostText} characters; this one is {kept.Length}.")
            : kept;
    }

    private static Ag1Exception Refused(string message) => new(ErrorCodes.ToolArgumentsInvalid, message);
}
