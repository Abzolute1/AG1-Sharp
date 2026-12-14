using System.Buffers;
using System.Text;
using System.Text.Json;

namespace Ag1.Host.Mcp.Catalog;

/// <summary>
/// Makes a <see cref="CatalogIndex"/>: from the cache file a line at a time, so that the file is never held whole, or from entries;
/// then merged with the curated list as the directory shows it. Each record is read by <see cref="RegistryReader"/>'s rules (one that is
/// not what the registry allows is left out and counted; of one name the latest is kept); the curated servers come first in their rank,
/// as the registry's own record when it lists them; a publisher that lists more than <see cref="CatalogCuration.BulkPublisher"/> servers
/// sorts last.
/// </summary>
internal sealed class CatalogIndexBuilder
{
    private static readonly JsonDocumentOptions Options = new() { MaxDepth = 32 };

    /// <summary>How many lines are read as records at once.</summary>
    private const int Wave = 4_096;

    /// <summary>How many threads read a wave: half the processors, at most eight, so that the PC stays responsive.</summary>
    private static readonly ParallelOptions Threads = new() { MaxDegreeOfParallelism = Math.Clamp(Environment.ProcessorCount / 2, 1, 8) };

    private readonly ArrayBufferWriter<byte> _text = new(1024 * 1024);
    private readonly List<CatalogRow> _rows = [];
    private readonly List<bool> _latest = [];
    private readonly List<CatalogEntry> _held = [];
    private readonly Dictionary<string, int> _byId = new(StringComparer.OrdinalIgnoreCase);
    private int _excluded;

    /// <summary>
    /// The index of the cache file <paramref name="path"/>, which <paramref name="meta"/> describes, merged with <paramref name="curated"/>.
    /// The lines are read in order and each wave of them is read as records on a few threads at once, so that 80,000 servers are indexed
    /// in well under two seconds without holding more than a wave.
    /// </summary>
    /// <exception cref="IOException">The file could not be read to its end.</exception>
    public static CatalogIndex FromFile(string path, CatalogFileMeta meta, IReadOnlyList<CatalogEntry> curated)
    {
        var builder = new CatalogIndexBuilder();
        var wave = new List<(long Offset, byte[] Record)>(Wave);
        CatalogFile.Each(path, RegistryReader.MaxRecordChars * 4, (offset, record) =>
        {
            wave.Add((offset, record.ToArray()));
            if (wave.Count == Wave)
            {
                builder.AddWave(wave);
            }
        });
        builder.AddWave(wave);
        return builder.Finish(curated, meta);
    }

    /// <summary>The index of <paramref name="registry"/>, held whole, merged with <paramref name="curated"/>.</summary>
    public static CatalogIndex FromEntries(IEnumerable<CatalogEntry> registry, IReadOnlyList<CatalogEntry> curated)
    {
        ArgumentNullException.ThrowIfNull(registry);
        var builder = new CatalogIndexBuilder();
        foreach (CatalogEntry entry in registry)
        {
            builder.Add(entry, latest: true, -1 - builder._held.Count, 0);
            builder._held.Add(entry);
        }

        return builder.Finish(curated, null);
    }

    /// <summary>Reads the records of <paramref name="wave"/> on a few threads, then adds them in the file's order, and empties it.</summary>
    private void AddWave(List<(long Offset, byte[] Record)> wave)
    {
        var read = new (CatalogEntry? Entry, bool Latest, bool Deleted)[wave.Count];
        Parallel.For(0, wave.Count, Threads, at => read[at] = Read(wave[at].Record));
        for (int at = 0; at < wave.Count; at++)
        {
            (CatalogEntry? entry, bool latest, bool deleted) = read[at];
            if (entry is not null)
            {
                Add(entry, latest, wave[at].Offset, wave[at].Record.Length);
            }
            else if (!deleted)
            {
                _excluded++;
            }
        }

        wave.Clear();
    }

    /// <summary>One record by <see cref="RegistryReader"/>'s rules; one that is not JSON is neither an entry nor deleted.</summary>
    private static (CatalogEntry? Entry, bool Latest, bool Deleted) Read(byte[] record)
    {
        try
        {
            using JsonDocument document = JsonDocument.Parse(record, Options);
            return RegistryReader.Entry(document.RootElement);
        }
        catch (JsonException)
        {
            return (null, false, false);
        }
    }

    private void Add(CatalogEntry entry, bool latest, long offset, int length)
    {
        CatalogRow row = Row(entry, offset, length);
        if (_byId.TryGetValue(entry.Id, out int at))
        {
            if ((latest && !_latest[at]) || (latest == _latest[at] && row.Updated > _rows[at].Updated))
            {
                (_rows[at], _latest[at]) = (row, latest);
            }

            return;
        }

        _byId[entry.Id] = _rows.Count;
        _rows.Add(row);
        _latest.Add(latest);
    }

    private CatalogIndex Finish(IReadOnlyList<CatalogEntry> curated, CatalogFileMeta? meta)
    {
        // A publisher that lists more than a hundred servers sorts last (curated servers apart).
        var perPublisher = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        foreach (string id in _byId.Keys)
        {
            string space = id[..id.IndexOf('/', StringComparison.Ordinal)];
            perPublisher[space] = perPublisher.GetValueOrDefault(space) + 1;
        }

        foreach ((string id, int at) in _byId)
        {
            if (perPublisher[id[..id.IndexOf('/', StringComparison.Ordinal)]] > CatalogCuration.BulkPublisher)
            {
                CatalogRow row = _rows[at];
                (row.Flags, row.Standing) = (row.Flags | CatalogRowFlags.Bulk, -1);
                _rows[at] = row;
            }
        }

        var picks = new Dictionary<string, CatalogEntry>(StringComparer.OrdinalIgnoreCase);
        foreach (CatalogEntry pick in curated)
        {
            if (!picks.TryAdd(pick.Id, pick))
            {
                continue;
            }

            if (_byId.TryGetValue(pick.Id, out int at))
            {
                CatalogRow row = _rows[at];
                (row.Rank, row.Stars, row.Flags) = (pick.Rank, pick.Stars, row.Flags & ~CatalogRowFlags.Bulk);
                _rows[at] = row;
            }
            else
            {
                _byId[pick.Id] = _rows.Count;
                _rows.Add(Row(pick, -1 - _held.Count, 0));
                _held.Add(pick);
            }
        }

        return new CatalogIndex(_text.WrittenSpan.ToArray(), [.. _rows], _held, picks, meta, _excluded);
    }

    private CatalogRow Row(CatalogEntry entry, long offset, int length)
    {
        var row = new CatalogRow
        {
            Text = _text.WrittenCount,
            Rank = entry.Rank,
            Stars = entry.Stars,
            Standing = (sbyte)entry.Standing,
            Published = entry.PublishedAt?.UtcTicks ?? 0,
            Updated = entry.UpdatedAt?.UtcTicks ?? 0,
            Offset = offset,
            Length = length,
            Flags = (entry.Local ? CatalogRowFlags.Local : CatalogRowFlags.None) | (entry.Remote ? CatalogRowFlags.Remote : CatalogRowFlags.None)
                | (entry.CredentialsRequired ? CatalogRowFlags.CredentialsRequired : CatalogRowFlags.None)
                | (entry.Deprecated ? CatalogRowFlags.Deprecated : CatalogRowFlags.None) | (entry.Bulk ? CatalogRowFlags.Bulk : CatalogRowFlags.None),
        };
        row.Version = Put(entry.Version);
        row.LowName = Put(entry.Name.ToLowerInvariant());
        row.LowId = Put(entry.Id.ToLowerInvariant());
        row.LowPublisher = Put(entry.Publisher.ToLowerInvariant());
        row.LowDescription = Put(entry.Description.ToLowerInvariant());
        return row;
    }

    /// <summary>Appends <paramref name="text"/> in UTF-8, cut to what a row's length can say, and answers its length.</summary>
    private ushort Put(string text)
    {
        int length = Encoding.UTF8.GetByteCount(text);
        if (length > ushort.MaxValue)
        {
            text = text[..(ushort.MaxValue / 4)];
            length = Encoding.UTF8.GetByteCount(text);
        }

        Encoding.UTF8.GetBytes(text, _text.GetSpan(length));
        _text.Advance(length);
        return (ushort)length;
    }
}
