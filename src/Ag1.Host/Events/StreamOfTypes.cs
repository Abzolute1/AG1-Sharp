using Ag1.Domain.Ports;
using Ag1.Domain.Primitives;
using Ag1.Journal;

namespace Ag1.Host.Events;

/// <summary>
/// A session's events of given types, the types filtered by the journal so that no other event of the stream, nor its payload,
/// is read (audit 2026-12-02, J3). More types than one read filters by are read in groups and put back in stream order.
/// </summary>
internal static class StreamOfTypes
{
    private const int PageSize = 1_024;

    /// <summary>Every event of <paramref name="stream"/> whose type is one of <paramref name="types"/>, in stream order.</summary>
    public static async Task<List<JournalEvent>> ReadAsync(JournalReader reader, StreamId stream, IReadOnlyList<string> types, CancellationToken cancellationToken)
    {
        var all = new List<JournalEvent>();
        string[][] groups = [.. types.Chunk(JournalReader.MaxTypesPerRead)];
        foreach (string[] group in groups)
        {
            StreamVersion after = StreamVersion.Empty;
            while (true)
            {
                IReadOnlyList<JournalEvent> page = await reader.ReadStreamOfTypesAsync(stream, group, after, PageSize, cancellationToken).ConfigureAwait(false);
                all.AddRange(page);
                if (page.Count < PageSize)
                {
                    break;
                }

                after = new StreamVersion(page[^1].StreamSeq);
            }
        }

        if (groups.Length > 1)
        {
            all.Sort(static (one, other) => one.StreamSeq.CompareTo(other.StreamSeq));
        }

        return all;
    }

    /// <summary>The events of <paramref name="stream"/> whose type starts with one of <paramref name="prefixes"/>, in stream order.</summary>
    public static Task<List<JournalEvent>> ReadFamiliesAsync(JournalReader reader, StreamId stream, IReadOnlyList<string> prefixes, CancellationToken cancellationToken) =>
        ReadAsync(reader, stream, [.. Contracts.Events.EventRegistry.All.Select(static one => one.Type).Distinct(StringComparer.Ordinal).Where(type => prefixes.Any(prefix => type.StartsWith(prefix, StringComparison.Ordinal)))], cancellationToken);
}
