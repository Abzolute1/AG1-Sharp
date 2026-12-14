using System.Globalization;
using System.Text.Json;
using Ag1.Contracts.Ipc;

namespace Ag1.Host.Mcp.Catalog;

/// <summary>
/// The catalog as the Host holds it (the owner's request of 2026-12-03, and the coordinator's budget for 80,000 servers): the official
/// registry as last read, in the cache file of the data directory (<see cref="CatalogFile"/>), or, before any reading, nothing but the
/// curated list GitHub keeps, which this build ships and which always comes first. In memory it is a <see cref="CatalogIndex"/>, made off
/// the request path the first time the directory is used and let go after <see cref="Idle"/> unused; a server's whole record is read
/// from the file when a page shows it or a client opens it, and checked to be the one the index meant. A cache file that changes or
/// disappears under the index is noticed there, and the index is made again. Where and when the copy was read comes from the file's
/// last line, so it is known without the index.
/// </summary>
internal sealed class CatalogStore
{
    /// <summary>The source a refresh reads.</summary>
    public const string RegistryName = "Official MCP registry";

    /// <summary>How old a copy may be before opening the directory reads the registry again (D-P8-55).</summary>
    public static readonly TimeSpan MaxAge = TimeSpan.FromDays(1);

    /// <summary>How long the index is kept after the directory was last used.</summary>
    public static readonly TimeSpan Idle = TimeSpan.FromMinutes(5);

    private const string SnapshotName = "Snapshot shipped with AG1 Sharp";
    private const string SnapshotResource = "Ag1.Host.Mcp.Catalog.McpCatalogSnapshot.json";
    private static readonly JsonDocumentOptions Options = new() { MaxDepth = 32 };

    private readonly string _file;
    private readonly TimeProvider _time;
    private readonly Lock _gate = new();
    private readonly Dictionary<string, string?> _versions = new(StringComparer.OrdinalIgnoreCase);
    private IReadOnlyList<CatalogEntry>? _curated;
    private DateTimeOffset _shippedAt;
    private Held? _held;
    private CatalogIndex? _index;
    private Task<CatalogIndex>? _loading;
    private int _generation;
    private int _count = -1;
    private long _installed;
    private DateTimeOffset _used;

    /// <summary>The store of the data directory <paramref name="dataDirectory"/>, read the first time it is used.</summary>
    public CatalogStore(string dataDirectory, TimeProvider? time = null)
    {
        _file = Path.Combine(dataDirectory, "mcp-catalog", "registry.json");
        _time = time ?? TimeProvider.System;
    }

    /// <summary>Where a refresh writes the registry's records.</summary>
    public string File => _file;

    /// <summary>The registry's <c>ETag</c> of the last refresh's first page; null for none.</summary>
    public string? ETag => Current.File?.ETag;

    /// <summary>The index while it is in memory; null otherwise.</summary>
    public CatalogIndex? Loaded
    {
        get
        {
            lock (_gate)
            {
                return _index;
            }
        }
    }

    /// <summary>What lets the index in memory go once unused; it ends when it did so, or when the index was replaced or forgotten.</summary>
    internal Task Watching { get; private set; } = Task.CompletedTask;

    /// <summary>Whether the copy is the shipped one or older than <see cref="MaxAge"/>.</summary>
    public bool IsStale
    {
        get
        {
            Held held = Current;
            return held.File is null || _time.GetUtcNow() - held.FetchedAt >= MaxAge;
        }
    }

    /// <summary>Where the entries come from, with a note when the last refresh failed or records were left out.</summary>
    public McpCatalogSourceBody Source
    {
        get
        {
            Held held = Current;
            CatalogIndex? index = Loaded;
            int count = index?.Count ?? (_count >= 0 ? _count : held.File is null ? Curated().Count : 0);
            string? note = held.Note ?? (index is { Excluded: > 0 } ? string.Create(CultureInfo.InvariantCulture, $"{index.Excluded:N0} servers the registry lists were left out: their records are not complete or not what the registry allows.") : null);
            return new McpCatalogSourceBody(held.File is null ? SnapshotName : RegistryName, held.File?.Source ?? CatalogRefresher.Registry, held.FetchedAt.ToString("O", CultureInfo.InvariantCulture), held.File is null, count, note, IsStale);
        }
    }

    private Held Current
    {
        get
        {
            lock (_gate)
            {
                return _held ??= Read();
            }
        }
    }

    /// <summary>
    /// The index, made on a thread of the pool the first time (so that no request's thread waits on reading the file, and another request
    /// is answered meanwhile), then kept until the directory was not used for <see cref="Idle"/>.
    /// </summary>
    public Task<CatalogIndex> IndexAsync(CancellationToken cancellationToken)
    {
        lock (_gate)
        {
            _used = _time.GetUtcNow();
            if (_index is { } ready)
            {
                return Task.FromResult(ready);
            }

            int generation = _generation;
            if (_loading is { IsFaulted: true })
            {
                _loading = null;
            }

            _loading ??= Task.Run(() => Load(generation), CancellationToken.None);
            return _loading.WaitAsync(cancellationToken);
        }
    }

    /// <summary>The entry <paramref name="id"/>, whatever the case of its letters, read whole; null when there is none.</summary>
    public async Task<CatalogEntry?> FindAsync(string id, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(id);
        for (int attempt = 0; attempt < 2; attempt++)
        {
            CatalogIndex index = await IndexAsync(cancellationToken).ConfigureAwait(false);
            if (index.Find(id) is not { } row)
            {
                return null;
            }

            if (TryEntries(index, [row]) is [{ } entry])
            {
                return entry;
            }
        }

        return null;
    }

    /// <summary>
    /// The entries of <paramref name="rows"/> of <paramref name="index"/>, read whole; null when the cache file is no longer the one the
    /// index was made of, in which case the index is let go and the next use makes it again.
    /// </summary>
    public IReadOnlyList<CatalogEntry?>? TryEntries(CatalogIndex index, IReadOnlyList<int> rows)
    {
        ArgumentNullException.ThrowIfNull(index);
        ArgumentNullException.ThrowIfNull(rows);
        var entries = new CatalogEntry?[rows.Count];
        try
        {
            for (int at = 0; at < rows.Count; at++)
            {
                entries[at] = index.Held(rows[at]) ?? Read(index, rows[at]);
            }

            return entries;
        }
        catch (Exception changed) when (changed is IOException or UnauthorizedAccessException or InvalidDataException or JsonException)
        {
            Forget(index);
            return null;
        }
    }

    /// <summary>
    /// The version the catalog lists of <paramref name="id"/> for a server added from it: from the index when it is in memory, else as
    /// last known; null when not known yet, the first time it is asked, when the index is made once in the background to learn it.
    /// </summary>
    public string? VersionOf(string id)
    {
        ArgumentNullException.ThrowIfNull(id);
        CatalogIndex? index = Loaded;
        if (index is not null)
        {
            string? version = index.Find(id) is { } row ? index.VersionAt(row) : null;
            lock (_gate)
            {
                _versions[id] = version;
            }

            return version;
        }

        lock (_gate)
        {
            if (_versions.TryGetValue(id, out string? known))
            {
                return known;
            }

            _versions[id] = null;
        }

        // Asked first: the index is made once in the background, which notes the version of every server asked for so far.
        _ = IndexAsync(CancellationToken.None);
        return null;
    }

    /// <summary>
    /// Takes the cache file a refresh wrote whole at <paramref name="written"/>: it replaces the one before, and the index is made of it
    /// in the background when the directory is in use.
    /// </summary>
    /// <exception cref="InvalidDataException">The file just written is not one this build reads.</exception>
    public void Keep(string written)
    {
        ArgumentNullException.ThrowIfNull(written);
        if (CatalogFile.Meta(written) is null)
        {
            throw new InvalidDataException("The catalog just written could not be read back.");
        }

        System.IO.File.Move(written, _file, overwrite: true);
        CatalogFileMeta meta = CatalogFile.Meta(_file) ?? throw new InvalidDataException("The catalog just kept could not be read back.");
        bool inUse;
        lock (_gate)
        {
            _held = new Held(meta.FetchedAt, meta, null);
            inUse = _index is not null || _loading is not null;
            (_index, _loading) = (null, null);
            _generation++;
        }

        if (inUse)
        {
            _ = IndexAsync(CancellationToken.None);
        }
    }

    /// <summary>Marks the entries as read again now, unchanged (the registry answered that nothing changed).</summary>
    public void Unchanged(DateTimeOffset fetchedAt)
    {
        Held held = Current;
        lock (_gate)
        {
            _held = held with { FetchedAt = fetchedAt, Note = null };
        }
    }

    /// <summary>Keeps the entries as they are and says why the refresh failed.</summary>
    public void Failed(string why)
    {
        Held held = Current;
        lock (_gate)
        {
            _held = held with { Note = why };
        }
    }

    private CatalogIndex Load(int generation)
    {
        CatalogIndex built;
        try
        {
            built = Current.File is { } meta ? CatalogIndexBuilder.FromFile(_file, meta, Curated()) : CatalogIndexBuilder.FromEntries([], Curated());
        }
        catch (Exception gone) when (gone is IOException or UnauthorizedAccessException)
        {
            // The file went away or could not be read to its end: what is on disk now is read again.
            lock (_gate)
            {
                _held = null;
            }

            built = Current.File is { } meta ? CatalogIndexBuilder.FromFile(_file, meta, Curated()) : CatalogIndexBuilder.FromEntries([], Curated());
        }

        lock (_gate)
        {
            if (generation != _generation)
            {
                // The file was replaced while this was read: the caller gets what it asked for, and nothing keeps it.
                return built;
            }

            (_index, _loading, _count, _used) = (built, null, built.Count, _time.GetUtcNow());
            _installed++;
            foreach (string id in _versions.Keys.ToArray())
            {
                _versions[id] = built.Find(id) is { } row ? built.VersionAt(row) : null;
            }

            Watching = WatchAsync(_installed);
        }

        // Reading 80,000 records leaves some 80 MB of what was read behind: it is given back to Windows now, not at some later collection.
        Release();
        return built;
    }

    /// <summary>
    /// Lets the index installed as number <paramref name="installed"/> go, with the curated list it was made with, once the directory was
    /// not used for <see cref="Idle"/>, and gives their memory back to Windows. It holds no reference to the index meanwhile.
    /// </summary>
    private async Task WatchAsync(long installed)
    {
        while (true)
        {
            await Task.Delay(Idle, _time).ConfigureAwait(false);
            lock (_gate)
            {
                if (_installed != installed || _index is null)
                {
                    return;
                }

                if (_time.GetUtcNow() - _used < Idle)
                {
                    continue;
                }

                (_index, _curated) = (null, null);
            }

            Release();
            return;
        }
    }

    /// <summary>
    /// A full, compacting collection that returns the memory it frees to Windows: after an index is made (what was read to make it is
    /// garbage) and after one is let go. Rare (once a load, and once each time the directory falls idle), off any request's path.
    /// </summary>
    private static void Release() => GC.Collect(2, GCCollectionMode.Aggressive, blocking: true, compacting: true);

    /// <summary>Lets <paramref name="index"/> go because the file is no longer the one it was made of; the file's last line is read again.</summary>
    private void Forget(CatalogIndex index)
    {
        lock (_gate)
        {
            if (ReferenceEquals(_index, index))
            {
                (_index, _loading, _held) = (null, null, null);
                _generation++;
            }
        }
    }

    /// <summary>The record of <paramref name="row"/> from the cache file, checked to be the file and the server the index meant.</summary>
    private CatalogEntry Read(CatalogIndex index, int row)
    {
        CatalogFileMeta file = index.File ?? throw new InvalidDataException("The index holds no file.");
        var now = new FileInfo(_file);
        if (!now.Exists || now.Length != file.Length || now.LastWriteTimeUtc != file.Written)
        {
            throw new InvalidDataException("The catalog's file changed.");
        }

        ref readonly CatalogRow at = ref index.Row(row);
        byte[] record = CatalogFile.ReadAt(_file, at.Offset, at.Length);
        using JsonDocument document = JsonDocument.Parse(record, Options);
        CatalogEntry entry = RegistryReader.Entry(document.RootElement).Entry ?? throw new InvalidDataException("The catalog's record is not the one indexed.");
        return index.IsIdOf(row, entry.Id)
            ? index.Overlay(row, entry)
            : throw new InvalidDataException("The catalog's record is not the one indexed.");
    }

    /// <summary>Where and when the copy on disk was read; the shipped list's when there is none this build reads.</summary>
    private Held Read()
    {
        if (CatalogFile.Meta(_file) is { } meta)
        {
            return new Held(meta.FetchedAt, meta, null);
        }

        _ = Curated();
        return new Held(_shippedAt, null, null);
    }

    /// <summary>The curated list this build ships, in its rank, each with its rank and stars.</summary>
    private IReadOnlyList<CatalogEntry> Curated()
    {
        lock (_gate)
        {
            if (_curated is { } kept)
            {
                return kept;
            }

            using Stream stream = typeof(CatalogStore).Assembly.GetManifestResourceStream(SnapshotResource)
                ?? throw new InvalidOperationException("The build has no MCP catalog snapshot.");
            using JsonDocument document = JsonDocument.Parse(stream, Options);
            _shippedAt = DateTimeOffset.TryParse(CatalogText.Member(document.RootElement, "fetchedAt"), CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out DateTimeOffset at) ? at : DateTimeOffset.UnixEpoch;
            _curated = CatalogCuration.Read(document.RootElement);
            return _curated;
        }
    }

    /// <summary>When the copy was read, the file it is in (null for the shipped list), and why the last refresh failed.</summary>
    private sealed record Held(DateTimeOffset FetchedAt, CatalogFileMeta? File, string? Note);
}
