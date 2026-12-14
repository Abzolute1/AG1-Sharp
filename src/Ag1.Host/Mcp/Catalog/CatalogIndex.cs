using System.Text;

namespace Ag1.Host.Mcp.Catalog;

/// <summary>
/// The directory in memory (2026-12-03, the coordinator's budget for 80,000 servers: at most 40 MB held, a search under 100 ms): of each
/// server only what a search, a filter and the order need, in <see cref="CatalogRow"/>s over one buffer of UTF-8 words, and where its
/// record starts in the cache file, which is read again for the rows a page shows and the server a client opens. Every server stays
/// searchable: its name, id, publisher and description are all here, in lower case. The entries it holds whole are the curated ones the
/// registry does not list (and, for an index made from entries, those). Made by <see cref="CatalogIndexBuilder"/>; never changed after.
/// </summary>
internal sealed class CatalogIndex
{
    private readonly byte[] _text;
    private readonly CatalogRow[] _rows;
    private readonly int[] _order;
    private readonly int[] _byId;
    private readonly IReadOnlyList<CatalogEntry> _held;
    private readonly IReadOnlyDictionary<string, CatalogEntry> _curated;

    internal CatalogIndex(byte[] text, CatalogRow[] rows, IReadOnlyList<CatalogEntry> held, IReadOnlyDictionary<string, CatalogEntry> curated, CatalogFileMeta? file, int excluded)
    {
        (_text, _rows, _held, _curated, File, Excluded) = (text, rows, held, curated, file, excluded);
        _order = [.. Enumerable.Range(0, rows.Length)];
        Array.Sort(_order, (left, right) => Compare(left, 0, right, 0));
        _byId = [.. Enumerable.Range(0, rows.Length)];
        Array.Sort(_byId, (left, right) => LowId(left).SequenceCompareTo(LowId(right)));
        foreach (CatalogRow row in rows)
        {
            FeaturedCount += row.Featured ? 1 : 0;
            LocalCount += row.Has(CatalogRowFlags.Local) ? 1 : 0;
            RemoteCount += row.Has(CatalogRowFlags.Remote) ? 1 : 0;
            FreeCount += row.Has(CatalogRowFlags.CredentialsRequired) ? 0 : 1;
        }
    }

    /// <summary>How many servers it holds.</summary>
    public int Count => _rows.Length;

    /// <summary>How many records of the file were left out as incomplete or not what the registry allows.</summary>
    public int Excluded { get; }

    /// <summary>The cache file its rows point into, as it was when they were read; null when it holds every entry itself.</summary>
    public CatalogFileMeta? File { get; }

    /// <summary>The rows in the directory's order when nothing is searched.</summary>
    public IReadOnlyList<int> Order => _order;

    /// <summary>How many are featured, run on this PC, are remote, and need no key.</summary>
    public int FeaturedCount { get; }

    /// <inheritdoc cref="FeaturedCount"/>
    public int LocalCount { get; }

    /// <inheritdoc cref="FeaturedCount"/>
    public int RemoteCount { get; }

    /// <inheritdoc cref="FeaturedCount"/>
    public int FreeCount { get; }

    /// <summary>The bytes the index holds, roughly: its text, rows and orders.</summary>
    public long Bytes => _text.Length + (_rows.Length * 64L) + (_order.Length * 8L);

    /// <summary>Row <paramref name="row"/>.</summary>
    public ref readonly CatalogRow Row(int row) => ref _rows[row];

    /// <summary>The version of row <paramref name="row"/>.</summary>
    public string VersionAt(int row) => Encoding.UTF8.GetString(Segment(row, 0));

    /// <summary>Whether <paramref name="id"/> is the id of row <paramref name="row"/>, whatever the case of its letters.</summary>
    public bool IsIdOf(int row, string id)
    {
        ArgumentNullException.ThrowIfNull(id);
        return LowId(row).SequenceEqual(Encoding.UTF8.GetBytes(id.ToLowerInvariant()));
    }

    /// <summary>The row of <paramref name="id"/>, whatever the case of its letters; null when there is none.</summary>
    public int? Find(string id)
    {
        ArgumentNullException.ThrowIfNull(id);
        byte[] wanted = Encoding.UTF8.GetBytes(id.ToLowerInvariant());
        int low = 0, high = _byId.Length - 1;
        while (low <= high)
        {
            int middle = low + ((high - low) / 2);
            int compared = LowId(_byId[middle]).SequenceCompareTo(wanted);
            if (compared == 0)
            {
                return _byId[middle];
            }

            (low, high) = compared < 0 ? (middle + 1, high) : (low, middle - 1);
        }

        return null;
    }

    /// <summary>The entry of row <paramref name="row"/> when the index holds it whole; null when its record is in the file.</summary>
    public CatalogEntry? Held(int row) => _rows[row].Offset < 0 ? Overlay(row, _held[(int)(-1 - _rows[row].Offset)]) : null;

    /// <summary>
    /// The entry of row <paramref name="row"/> as the directory shows it, from <paramref name="read"/> (its record as the file holds it): with
    /// its curated rank and stars, whether its publisher is a bulk one, and the curated icon and repository when its record names none.
    /// </summary>
    public CatalogEntry Overlay(int row, CatalogEntry read)
    {
        ArgumentNullException.ThrowIfNull(read);
        ref readonly CatalogRow at = ref _rows[row];
        CatalogEntry? pick = at.Featured ? _curated.GetValueOrDefault(read.Id) : null;
        return read with
        {
            Rank = at.Rank,
            Stars = at.Stars,
            Bulk = at.Has(CatalogRowFlags.Bulk),
            Icons = read.Icons.Count > 0 || pick is null ? read.Icons : pick.Icons,
            Repository = read.Repository ?? pick?.Repository,
        };
    }

    /// <summary>The order of two rows that scored <paramref name="leftScore"/> and <paramref name="rightScore"/>: best first.</summary>
    public int Compare(int left, int leftScore, int right, int rightScore)
    {
        ref readonly CatalogRow a = ref _rows[left];
        ref readonly CatalogRow b = ref _rows[right];
        int compared = rightScore.CompareTo(leftScore);
        if (compared == 0)
        {
            compared = (a.Featured ? a.Rank : int.MaxValue).CompareTo(b.Featured ? b.Rank : int.MaxValue);
        }

        if (compared == 0)
        {
            compared = b.Standing.CompareTo(a.Standing);
        }

        if (compared == 0)
        {
            compared = (b.Updated != 0 ? b.Updated : b.Published).CompareTo(a.Updated != 0 ? a.Updated : a.Published);
        }

        return compared != 0 ? compared : LowName(left).SequenceCompareTo(LowName(right));
    }

    /// <summary>The lower-case name, id, publisher and description of row <paramref name="row"/>, in UTF-8.</summary>
    public ReadOnlySpan<byte> LowName(int row) => Segment(row, 1);

    /// <inheritdoc cref="LowName"/>
    public ReadOnlySpan<byte> LowId(int row) => Segment(row, 2);

    /// <inheritdoc cref="LowName"/>
    public ReadOnlySpan<byte> LowPublisher(int row) => Segment(row, 3);

    /// <inheritdoc cref="LowName"/>
    public ReadOnlySpan<byte> LowDescription(int row) => Segment(row, 4);

    private ReadOnlySpan<byte> Segment(int row, int part)
    {
        ref readonly CatalogRow at = ref _rows[row];
        ReadOnlySpan<ushort> lengths = [at.Version, at.LowName, at.LowId, at.LowPublisher, at.LowDescription];
        int start = at.Text;
        for (int before = 0; before < part; before++)
        {
            start += lengths[before];
        }

        return _text.AsSpan(start, lengths[part]);
    }
}
