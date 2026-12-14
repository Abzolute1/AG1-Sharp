using Ag1.Contracts.Events;
using Ag1.Domain.Ids;
using Ag1.Domain.Ports;
using Ag1.Kernel.Execution;

namespace Ag1.Kernel.Memory;

/// <summary>
/// A scope's memory document as the journal holds it now (P4.4 contract 4): the head the journal names, and the stored
/// document under its digest. A document is the same bytes forever under its digest, so a decoded one may be kept.
/// </summary>
internal static class MemoryStore
{
    /// <summary>The journal's key of a scope's document: <c>workspace/&lt;wsp_id&gt;</c> or <c>user</c> (D4).</summary>
    public static string Key(MemoryScope scope, WorkspaceId workspace) => scope == MemoryScope.User ? "user" : "workspace/" + workspace;

    /// <summary>The document and its head; the empty document and no head before the first write.</summary>
    public static Task<(MemoryDocument Document, MemoryHead? Head)> LoadAsync(KernelPorts ports, MemoryScope scope, WorkspaceId workspace, CancellationToken cancellationToken, IDictionary<Domain.Primitives.Sha256Digest, MemoryDocument>? known = null) =>
        LoadAsync(ports.Reader, ports.Blobs, scope, workspace, cancellationToken, known);

    /// <summary>The document and its head, read from <paramref name="reader"/> and <paramref name="blobs"/>.</summary>
    public static async Task<(MemoryDocument Document, MemoryHead? Head)> LoadAsync(IJournalReader reader, IBlobStore blobs, MemoryScope scope, WorkspaceId workspace, CancellationToken cancellationToken, IDictionary<Domain.Primitives.Sha256Digest, MemoryDocument>? known = null)
    {
        MemoryHead? head = await reader.FindMemoryHeadAsync(Key(scope, workspace), cancellationToken).ConfigureAwait(false);
        if (head is null)
        {
            return (MemoryDocument.Empty(scope, scope == MemoryScope.Workspace ? workspace : null), null);
        }

        if (known is not null && known.TryGetValue(head.Digest, out MemoryDocument? kept))
        {
            return (kept, head);
        }

        MemoryDocument document = MemoryDocument.Decode(await ReceiptStore.ReadAsync(blobs, head.Digest, cancellationToken).ConfigureAwait(false));
        known?.TryAdd(head.Digest, document);
        return (document, head);
    }
}
