using System.Globalization;
using System.Text.Json;
using Ag1.Contracts.Events;
using Ag1.Domain.Canonical;
using Ag1.Domain.Ids;

namespace Ag1.Kernel.Memory;

/// <summary>
/// One scope's memory document (P4.4 contract 4; plan revision 38, S3): its version and every entry, active and
/// archived, stored as canonical JSON under its digest. A write makes a new document from the one it read; the journal
/// accepts it only when that one is still the current (compare-and-swap, D4).
/// </summary>
/// <param name="Scope">The scope.</param>
/// <param name="WorkspaceId">The workspace, for the workspace scope.</param>
/// <param name="Version">The version; 0 before the first write.</param>
/// <param name="Entries">Every entry, in the order they were added.</param>
internal sealed record MemoryDocument(MemoryScope Scope, WorkspaceId? WorkspaceId, int Version, IReadOnlyList<MemoryEntry> Entries)
{
    /// <summary>What an entry's <see cref="MemoryEntry.By"/> says when the owner wrote its text.</summary>
    public const string ByOwner = "owner";

    /// <summary>What an entry's <see cref="MemoryEntry.By"/> says when a model wrote its text.</summary>
    public const string ByModel = "model";

    /// <summary>The empty document of a scope, before its first write.</summary>
    public static MemoryDocument Empty(MemoryScope scope, WorkspaceId? workspace) => new(scope, workspace, 0, []);

    public IEnumerable<MemoryEntry> Active => Entries.Where(static entry => entry.Active);

    /// <summary>The canonical bytes, as stored.</summary>
    public byte[] Encode()
    {
        using var buffer = new MemoryStream();
        using (var writer = new Utf8JsonWriter(buffer))
        {
            writer.WriteStartObject();
            writer.WriteString("scope", Scope == MemoryScope.User ? "user" : "workspace");
            if (WorkspaceId is { } workspace)
            {
                writer.WriteString("workspaceId", workspace.ToString());
            }

            writer.WriteNumber("version", Version);
            writer.WriteStartArray("entries");
            foreach (MemoryEntry entry in Entries)
            {
                entry.Write(writer);
            }

            writer.WriteEndArray();
            writer.WriteEndObject();
        }

        return CanonicalJson.Canonicalize(buffer.ToArray());
    }

    /// <summary>Reads a stored document.</summary>
    public static MemoryDocument Decode(ReadOnlySpan<byte> stored)
    {
        using JsonDocument document = JsonDocument.Parse(stored.ToArray());
        JsonElement root = document.RootElement;
        MemoryScope scope = string.Equals(root.GetProperty("scope").GetString(), "user", StringComparison.Ordinal) ? MemoryScope.User : MemoryScope.Workspace;
        WorkspaceId? workspace = root.TryGetProperty("workspaceId", out JsonElement id) ? Ag1.Domain.Ids.WorkspaceId.Parse(id.GetString()!) : null;
        return new MemoryDocument(scope, workspace, root.GetProperty("version").GetInt32(), [.. root.GetProperty("entries").EnumerateArray().Select(MemoryEntry.Read)]);
    }

    /// <summary>
    /// The entries shown at a request: at most <paramref name="count"/> active ones, core first, then the latest
    /// changed; of two changed in the same millisecond, the one that comes later in <paramref name="entries"/>.
    /// </summary>
    public static IReadOnlyList<MemoryEntry> Injected(IEnumerable<MemoryEntry> entries, int count) =>
        [.. entries
            .Select(static (entry, index) => (Entry: entry, Index: index))
            .Where(static pair => pair.Entry.Active)
            .OrderByDescending(static pair => pair.Entry.Core)
            .ThenByDescending(static pair => pair.Entry.UpdatedUtc, StringComparer.Ordinal)
            .ThenByDescending(static pair => pair.Index)
            .Select(static pair => pair.Entry)
            .Take(count)];

    /// <summary>The time a write stamps on what it changes: UTC, to the millisecond, sortable as text.</summary>
    public static string Stamp(DateTimeOffset now) => now.UtcDateTime.ToString("yyyy-MM-ddTHH:mm:ss.fffZ", CultureInfo.InvariantCulture);
}
