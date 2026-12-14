using Ag1.Domain.Ids;

namespace Ag1.Contracts.Ipc;

/// <summary>
/// The owner's memory methods (owner memory of 2026-12-12): the entries a model is given about the owner, and those of one workspace, which
/// the owner lists, adds, edits, archives, restores and deletes. Every method is owner only. The owner's own write asks nothing and is
/// journaled as <c>memory.written</c> on the policy stream. A body that names no workspace means the owner's own document, the user scope.
/// </summary>
public static class MemoryMethods
{
    /// <summary>Every entry of one document, active first, then archived.</summary>
    public const string List = "memory.list";

    /// <summary>Adds an entry; it is active at once.</summary>
    public const string Add = "memory.add";

    /// <summary>Changes an entry's text or priority.</summary>
    public const string Edit = "memory.edit";

    /// <summary>Takes an active entry out of what the model is given; it can be restored.</summary>
    public const string Archive = "memory.archive";

    /// <summary>Brings an archived entry back.</summary>
    public const string Restore = "memory.restore";

    /// <summary>Takes an entry out of the document for good: never shown again and not restorable.</summary>
    public const string Delete = "memory.delete";

    /// <summary>The most active entries of one document; the journal refuses more.</summary>
    public const int MostActive = 40;

    /// <summary>The most UTF-16 units of an entry's text.</summary>
    public const int MostText = 400;

    /// <summary>
    /// What delete does and does not do, said wherever the owner deletes: the journal is a chain of hashes that is never rewritten, so an
    /// earlier version of the document, with the entry in it, stays in the journal's history.
    /// </summary>
    public const string DeleteNote = "Deleted entries are never given to a model again and cannot be restored here; the journal's history still holds the earlier versions of the list.";

    /// <summary>Every method of this family; all are owner only.</summary>
    public static IReadOnlyList<string> All { get; } = [List, Add, Edit, Archive, Restore, Delete];
}

/// <summary>Which document: a workspace's, or with no workspace the owner's own.</summary>
/// <param name="WorkspaceId">The workspace; null for the entries about the owner.</param>
/// <param name="Archived">Whether archived entries are listed too; they are by default.</param>
public sealed record MemoryScopeBody(WorkspaceId? WorkspaceId = null, bool? Archived = null);

/// <summary>An entry to add.</summary>
/// <param name="Text">What it says, 1 to 400 characters.</param>
/// <param name="WorkspaceId">The workspace; null for an entry about the owner.</param>
/// <param name="Core">Whether its priority is core; normal when absent.</param>
public sealed record MemoryAddBody(string Text, WorkspaceId? WorkspaceId = null, bool? Core = null);

/// <summary>A change to an entry: its text, its priority or both.</summary>
/// <param name="Id">The entry, <c>mem_...</c>.</param>
/// <param name="Text">Its new text, when it changes.</param>
/// <param name="Core">Its new priority, when it changes.</param>
/// <param name="WorkspaceId">The workspace; null for an entry about the owner.</param>
public sealed record MemoryEditBody(string Id, string? Text = null, bool? Core = null, WorkspaceId? WorkspaceId = null);

/// <summary>One entry, to archive, restore or delete.</summary>
/// <param name="Id">The entry, <c>mem_...</c>.</param>
/// <param name="WorkspaceId">The workspace; null for an entry about the owner.</param>
public sealed record MemoryRefBody(string Id, WorkspaceId? WorkspaceId = null);

/// <summary>One entry as the owner is shown it.</summary>
/// <param name="Id">The entry, <c>mem_...</c>.</param>
/// <param name="Text">What it says.</param>
/// <param name="Kind">decision, style, breakage or fact.</param>
/// <param name="Core">Whether its priority is core.</param>
/// <param name="Active">Whether a model is given it; false for an archived entry.</param>
/// <param name="UpdatedUtc">When it last changed, UTC.</param>
/// <param name="By"><c>owner</c> or <c>model</c>, who wrote its text last; null when the document does not say.</param>
public sealed record MemoryEntryBody(string Id, string Text, string Kind, bool Core, bool Active, string UpdatedUtc, string? By = null);

/// <summary>A document's entries, active first, then archived, each in the order it was added.</summary>
/// <param name="Version">The document's version; 0 before its first write.</param>
/// <param name="ActiveCount">How many entries are active.</param>
/// <param name="MostActive">The most active entries the document may hold.</param>
/// <param name="Entries">The entries.</param>
/// <param name="WorkspaceId">The workspace; null for the entries about the owner.</param>
/// <param name="Changed">The entry the call changed, when it changed one.</param>
public sealed record MemoryListBody(int Version, int ActiveCount, int MostActive, IReadOnlyList<MemoryEntryBody> Entries, WorkspaceId? WorkspaceId = null, string? Changed = null);
