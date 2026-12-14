using Ag1.Contracts.Events;
using Ag1.Domain.Errors;
using Ag1.Domain.StateMachines;
using Ag1.Journal.Rows;
using Ag1.Journal.Storage;

namespace Ag1.Journal.Projection;

/// <summary>
/// Projection rules for <c>memory.written</c> (design spec P4.4 contract 4; plan revision 35,
/// design notes D4): one versioned document per scope, changed only by compare-and-swap on its
/// current digest, stored as a blob, at most 40 active entries; written by a started <c>memory</c> operation of the
/// session, for its own workspace or for the user, and a write to the user's document only by an operation the
/// user approved.
/// </summary>
internal static class MemoryRules
{
    /// <summary>The most active entries of one document.</summary>
    public const int MaxActive = 40;

    /// <summary>The key of the user's document.</summary>
    public const string UserScope = "user";

    public static void Write(MemoryWritten written, SessionRow session, in EventContext context, JournalTables tables)
    {
        SessionRules.RequireActive(session, "The memory written by");
        if (written.OperationId is not { } operationId || written.Removed is not null)
        {
            throw Reject.InvalidPayload("A session writes memory by its memory operation, and removes no entry; only the owner's own write removes one.");
        }

        OperationRow operation = OperationRules.Load(operationId, session, tables);
        if (operation.State != OperationState.Started)
        {
            throw Reject.Precondition($"Memory is written by a started operation; {operation.OperationId} is {operation.State}.");
        }

        string scope = ScopeKey(written, session);
        if (written.Scope == MemoryScope.User && !tables.Approvals.WasApproved(operation.OperationId))
        {
            throw Reject.Precondition($"A write to the user's memory asks the user; operation {operation.OperationId} was not approved.");
        }

        Store(written, scope, context, tables);
    }

    /// <summary>
    /// The owner's own write (journal schema 18, owner memory of 2026-12-12), on the policy stream: it names no operation and asks nobody, since
    /// only the owner's connection may send it, and it is the one write that may remove entries for good. The rest is a write's rules.
    /// </summary>
    public static void OwnerWrite(MemoryWritten written, in EventContext context, JournalTables tables)
    {
        if (written.OperationId is not null)
        {
            throw Reject.InvalidPayload("The owner's own memory write names no operation.");
        }

        string scope = written switch
        {
            { Scope: MemoryScope.User, WorkspaceId: null } => UserScope,
            { Scope: MemoryScope.Workspace, WorkspaceId: { } workspace } => "workspace/" + workspace,
            _ => throw Reject.InvalidPayload("An owner's write names a workspace for the workspace scope, and none for the user scope."),
        };
        Store(written, scope, context, tables);
    }

    private static void Store(MemoryWritten written, string scope, in EventContext context, JournalTables tables)
    {
        if (written.ActiveEntries is < 0 or > MaxActive)
        {
            throw new JournalException(ErrorCodes.ProjectionCapacity, $"A memory document holds at most {MaxActive} active entries.");
        }

        Domain.Ids.MemoryId[] changed = [.. written.Added, .. written.Updated, .. written.Archived, .. written.Removed ?? []];
        if (changed.Length == 0 || changed.Distinct().Count() != changed.Length)
        {
            throw Reject.InvalidPayload("A write changes at least one entry and names each entry it changes once.");
        }

        // The blob store is not a projection: a rebuild has no index of it, so the document is looked for when the
        // write is appended, and the journal's verification checks every stored blob apart from this rule.
        if (!context.Replaying && tables.Blobs.FindSize(written.Digest) is null)
        {
            throw Reject.NotFound($"The memory document {written.Digest}");
        }

        MemoryDocRow? current = tables.Memory.Find(scope);
        bool swaps = current is null
            ? written.Version == 1 && written.PreviousDigest is null
            : written.Version == current.Version + 1 && written.PreviousDigest == current.Digest;
        if (!swaps)
        {
            throw new JournalException(
                ErrorCodes.ConcurrencyConflict,
                $"The memory document '{scope}' is at version {current?.Version ?? 0}; a write names that version's digest and the next number.");
        }

        tables.Memory.Write(new MemoryDocRow(scope, written.Version, written.Digest, written.ActiveEntries, context.Seq));
    }

    /// <summary><c>workspace/&lt;wsp_id&gt;</c> for the session's own workspace, or <c>user</c>.</summary>
    private static string ScopeKey(MemoryWritten written, SessionRow session) => written.Scope switch
    {
        MemoryScope.Workspace when written.WorkspaceId == session.WorkspaceId => "workspace/" + session.WorkspaceId,
        MemoryScope.User when written.WorkspaceId is null => UserScope,
        _ => throw Reject.InvalidPayload("A write names the workspace scope of the session's own workspace, or the user scope without a workspace."),
    };
}
