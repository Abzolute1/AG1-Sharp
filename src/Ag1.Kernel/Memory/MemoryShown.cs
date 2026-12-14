namespace Ag1.Kernel.Memory;

/// <summary>The entries shown at one request.</summary>
/// <param name="Workspace">The workspace's, at most 16.</param>
/// <param name="Owner">Every active entry about the owner.</param>
internal sealed record MemoryShown(IReadOnlyList<MemoryEntry> Workspace, IReadOnlyList<MemoryEntry> Owner);
