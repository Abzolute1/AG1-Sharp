using Ag1.Domain.Ids;

namespace Ag1.Desktop.Presentation.Pages;

/// <summary>A granted folder's active entries on Settings → Memories, which the page lists and deletes and nothing else.</summary>
/// <param name="WorkspaceId">The folder's workspace.</param>
/// <param name="RootPath">The folder.</param>
/// <param name="Entries">Its active entries.</param>
public sealed record FolderMemories(WorkspaceId WorkspaceId, string RootPath, IReadOnlyList<MemoryEntryRow> Entries);
