using Ag1.Contracts.Events;
using Ag1.Domain.Ids;
using Ag1.Domain.Primitives;
using Ag1.Kernel.Execution;
using Ag1.Kernel.Turns;

namespace Ag1.Kernel.Memory;

/// <summary>
/// What the tail is given of memory (P4.4 contract 4; plan revision 38, S3 and S6; owner memory of 2026-12-12). The workspace's document
/// fills <c>&lt;memory&gt;</c>: at most 16 active entries, core first, then the latest changed, one line each. The document about the owner
/// fills <c>&lt;owner_preferences&gt;</c> apart from it, every active entry at every request, under a lead line that says they are the owner's
/// standing instructions: they never compete with the workspace's for its 16 places. Every <c>file:</c> source of a shown entry is hashed again
/// for every request, in the request's one contained freshness check; an entry with a source that is stale, missing or could not be checked
/// is marked so. Nothing of this is ever written into the conversation.
/// </summary>
internal sealed class MemoryInjection
{
    /// <summary>The most workspace entries shown at one request.</summary>
    public const int Shown = 16;

    /// <summary>What an entry whose sources are not all current starts with (contract 4).</summary>
    public const string Doubtful = "verify original/current source before use: ";

    /// <summary>The first line of <c>&lt;owner_preferences&gt;</c>: what its entries are and how the model is to take them.</summary>
    public const string OwnerLead = "The owner's standing preferences, saved by them or with their approval. Follow each one in this session unless the owner says otherwise here.";

    private readonly Dictionary<Sha256Digest, MemoryDocument> _known = [];

    /// <summary>
    /// The entries shown at this request: the workspace's at most 16, and every active one about the owner; none of a scope the owner
    /// turned off (<see cref="KernelOptions.OwnerMemory"/>, <see cref="KernelOptions.FolderMemory"/>), whose document is then not even read.
    /// </summary>
    public async Task<MemoryShown> ShownAsync(KernelPorts ports, WorkspaceId workspace, KernelOptions options, CancellationToken cancellationToken)
    {
        IReadOnlyList<MemoryEntry> workspaceMemory = options.FolderMemory ? (await MemoryStore.LoadAsync(ports, MemoryScope.Workspace, workspace, cancellationToken, _known).ConfigureAwait(false)).Document.Entries : [];
        IReadOnlyList<MemoryEntry> userMemory = options.OwnerMemory ? (await MemoryStore.LoadAsync(ports, MemoryScope.User, workspace, cancellationToken, _known).ConfigureAwait(false)).Document.Entries : [];
        return new MemoryShown(MemoryDocument.Injected(workspaceMemory, Shown), MemoryDocument.Injected(userMemory, int.MaxValue));
    }

    /// <summary>The files the shown entries cite: what the freshness check hashes for them.</summary>
    public static IReadOnlyList<(string Path, string Sha256)> Files(MemoryShown shown) =>
        [.. shown.Owner.Concat(shown.Workspace).SelectMany(static entry => entry.Sources).Select(KernelTools.FileReference).OfType<(string Path, string Sha256)>()];

    /// <summary>The sections' lines, given what the freshness check found; null when it could not check.</summary>
    public static MemoryLines Lines(MemoryShown shown, IReadOnlyDictionary<string, string?>? found) => new(
        [.. shown.Workspace.Select(entry => Marked(entry, found) + $"{entry.Id} [{entry.Kind}, {(entry.Core ? "core" : "normal")}] {TailProjections.OneLine(entry.Text)}")],
        shown.Owner.Count == 0 ? [] : [OwnerLead, .. shown.Owner.Select(entry => Marked(entry, found) + $"{entry.Id}: {TailProjections.OneLine(entry.Text)}")]);

    private static string Marked(MemoryEntry entry, IReadOnlyDictionary<string, string?>? found) => Current(entry, found) ? string.Empty : Doubtful;

    /// <summary>Whether every file the entry cites hashes, now, to the digest it cites; an unchecked file is not current.</summary>
    private static bool Current(MemoryEntry entry, IReadOnlyDictionary<string, string?>? found) =>
        entry.Sources.Select(KernelTools.FileReference).OfType<(string Path, string Sha256)>()
            .All(file => found is not null && string.Equals(found.GetValueOrDefault(file.Path), file.Sha256, StringComparison.Ordinal));
}
