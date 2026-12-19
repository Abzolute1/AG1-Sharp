using System.Globalization;
using Ag1.Contracts.Events;

namespace Ag1.Kernel.Context.Compiler;

/// <summary>
/// The markers of one compile, kept as the ladder works (audit 2026-12-02, V12, V16, X4). It knows the markers that stood when the compile
/// began and what each covered, follows what the ladder prunes and archives with running counts instead of reading the whole branch again
/// at every step, and at the end words the markers the projection needs: a stretch of rounds pruned before keeps its marker for as long
/// as it stands; each stretch pruned now gets a marker of its own, so pruning one never changes the text of another; and every marker made
/// now names an archive of exactly the bytes that left the view where it stands.
/// </summary>
internal sealed class MarkerBook
{
    private readonly Slot[] _slots;
    private readonly CompileOptions _options;
    private readonly List<Covered> _catalogs = [];
    private readonly int[] _coveredBy;
    private int _openLow = -1;
    private (int Rounds, long Bytes, int Tokens)? _lastStretch;
    private (int Rounds, long Bytes) _open;

    public MarkerBook(Slot[] slots, CompileOptions options)
    {
        _slots = slots;
        _options = options;
        _coveredBy = new int[slots.Length];
        Array.Fill(_coveredBy, -1);
        Summary = Markers.Summary(slots, static slot => slot.InitialRung, options);
        Custody = InitialCustody();
        ReadCatalogs();
        Tokens = Initial.Sum(Cost);
    }

    /// <summary>An identifier as long as every archive's: a marker that will name one is as long with it as with its own.</summary>
    private static string LongestId { get; } = Domain.Ids.TypedId.Format(Domain.Ids.ArtifactId.FromValue(UInt128.MaxValue));

    /// <summary>The summary marker; a compile never changes it.</summary>
    public Marker? Summary { get; }

    /// <summary>The custody marker that stood when the compile began.</summary>
    public Marker? Custody { get; }

    /// <summary>Every marker that stood when the compile began, in the order they stood.</summary>
    public IReadOnlyList<Marker> Initial => [.. new[] { Summary, Custody }.OfType<Marker>().Concat(_catalogs.Select(static covered => covered.Marker)).OrderBy(static marker => marker.Index).ThenBy(static marker => Order(marker.Kind))];

    /// <summary>
    /// The estimated tokens of the markers as the ladder has left them so far. A marker made now is counted with an identifier of the length
    /// every archive's has, so this is what the final markers take, without working out their archives.
    /// </summary>
    public int Tokens { get; private set; }

    /// <summary>What a catalog marker for <paramref name="rounds"/> rounds with <paramref name="bytes"/> bytes of results takes: what a stretch must save to be worth one (V16).</summary>
    public int StretchTokens(int rounds, long bytes)
    {
        if (_lastStretch is { } last && last.Rounds == rounds && last.Bytes == bytes)
        {
            return last.Tokens;
        }

        int tokens = _options.Budget.EstimateTokens(_options.Forms.Catalog(rounds, bytes, LongestId, _options.Boundary).Text.Length);
        _lastStretch = (rounds, bytes, tokens);
        return tokens;
    }

    /// <summary>The estimated tokens of <paramref name="marker"/>.</summary>
    public int Cost(Marker marker) => _options.Budget.EstimateTokens(marker.Form.Units);

    /// <summary>
    /// A round from <paramref name="low"/> to <paramref name="high"/> was pruned now, the newest first: it joins the stretch pruned just after
    /// it when nothing but messages pruned now stands between them, and opens a stretch, with a marker of its own, otherwise.
    /// </summary>
    public void Pruned(int low, int high)
    {
        bool joins = _openLow > high;
        for (int index = high + 1; joins && index < _openLow; index++)
        {
            joins = PrunedNow(_slots[index]);
        }

        Slot[] round = _slots[low..(high + 1)];
        (int rounds, long bytes) = (Rounds(round), Bytes(round));
        if (joins)
        {
            Tokens -= StretchTokens(_open.Rounds, _open.Bytes);
            (rounds, bytes) = (rounds + _open.Rounds, bytes + _open.Bytes);
        }

        Tokens += StretchTokens(rounds, bytes);
        (_openLow, _open) = (low, (rounds, bytes));
    }

    /// <summary>
    /// The messages of <paramref name="archived"/> were archived now. The marker cost was
    /// calculated by <see cref="TokensIf"/> for this exact selection, immediately before commit.
    /// </summary>
    public void Archived(Slot[] archived, int markerTokens)
    {
        Tokens = markerTokens;
        if (_catalogs.Count > 0)
        {
            foreach (Slot slot in archived)
            {
                if (_coveredBy[slot.Index] is >= 0 and var at && !_catalogs[at].Dropped)
                {
                    _catalogs[at] = _catalogs[at] with { Dropped = true };
                }
            }
        }

        _openLow = -1;
    }

    /// <summary>What the markers take once <paramref name="archived"/> is archived and the custody marker takes <paramref name="custodyTokens"/>.</summary>
    public int TokensIf(bool[] archived, int custodyTokens)
    {
        bool[] dropped = new bool[_catalogs.Count];
        for (int index = 0; _catalogs.Count > 0 && index < archived.Length; index++)
        {
            if (archived[index] && _coveredBy[index] is >= 0 and var at)
            {
                dropped[at] = true;
            }
        }

        int tokens = (Summary is null ? 0 : Cost(Summary)) + custodyTokens;
        tokens += _catalogs.Where((covered, at) => !covered.Dropped && !dropped[at]).Sum(covered => Cost(covered.Marker));
        for (int index = 0; index < _slots.Length; index++)
        {
            if (!Free(_slots[index]))
            {
                continue;
            }

            int end = index;
            while (end + 1 < _slots.Length && Free(_slots[end + 1]))
            {
                end++;
            }

            Slot[] run = _slots[index..(end + 1)];
            tokens += StretchTokens(Rounds(run), Bytes(run));
            index = end;
        }

        return tokens;

        // A pruned round that stays pruned and that no catalog marker which still stands covers.
        bool Free(Slot slot) => slot.Rung == Rung.RoundPruned && !archived[slot.Index]
            && (_coveredBy[slot.Index] < 0 || _catalogs[_coveredBy[slot.Index]].Dropped || dropped[_coveredBy[slot.Index]]);
    }

    /// <summary>The tokens a custody marker for the stretches <paramref name="stretches"/> takes.</summary>
    public int CustodyTokens(string stretches) => _options.Budget.EstimateTokens(_options.Forms.Custody(stretches, LongestId, _options.Boundary).Text.Length);

    /// <summary>
    /// The markers of the projection as the ladder left it, in the order they stand: the summary; the custody marker, kept while nothing
    /// was archived now, else made anew; the catalog markers that stood and still cover only pruned rounds; and one for each other stretch.
    /// </summary>
    public IReadOnlyList<Marker> Final()
    {
        var markers = new List<Marker>();
        if (Summary is not null)
        {
            markers.Add(Summary);
        }

        if (FinalCustody() is { } custody)
        {
            markers.Add(custody);
        }

        markers.AddRange(_catalogs.Where(static covered => !covered.Dropped).Select(static covered => covered.Marker));
        markers.AddRange(NewStretches());
        return [.. markers.OrderBy(static marker => marker.Index).ThenBy(static marker => Order(marker.Kind))];
    }

    /// <summary>Where markers stand before the same message: the summary first, then the custody marker, then a catalog marker.</summary>
    public static int Order(MarkerKind kind) => kind switch
    {
        MarkerKind.Summary => 0,
        MarkerKind.Custody => 1,
        _ => 2,
    };

    private static bool PrunedNow(Slot slot) => slot.InitialRung < Rung.RoundPruned && slot.Rung == Rung.RoundPruned;

    private Marker? InitialCustody()
    {
        int first = Array.FindIndex(_slots, static slot => slot.InitialRung == Rung.SegmentArchived);
        if (first < 0)
        {
            return null;
        }

        long before = _slots[first].Item.Seq;
        string stretches = Markers.Stretches(_slots, static slot => slot.InitialRung);
        MarkerRecord? known = _options.Markers.FirstOrDefault(marker => marker.Kind == MarkerKind.Custody && marker.BeforeSeq == before);
        string state = known?.State ?? stretches;
        string? archive = Markers.Range(state) is null ? null : state[(state.IndexOf(' ', StringComparison.Ordinal) + 1)..];
        return Markers.Make(MarkerKind.Custody, _slots[first], state, _options, () => _options.Forms.Custody(stretches, archive, _options.Boundary));
    }

    /// <summary>
    /// The catalog markers that stood: each one a compile of this build made covers the rounds between its first and last position; every
    /// pruned round no such marker covers is pass 1's, under one marker for all of them, as that build worded it.
    /// </summary>
    private void ReadCatalogs()
    {
        if (!Array.Exists(_slots, static slot => slot.InitialRung == Rung.RoundPruned))
        {
            return;
        }

        var bySeq = new Dictionary<long, int>(_slots.Length);
        foreach (Slot slot in _slots)
        {
            bySeq[slot.Item.Seq] = slot.Index;
        }

        foreach (MarkerRecord known in _options.Markers.Where(static marker => marker.Kind == MarkerKind.Catalog))
        {
            if (Markers.Range(known.State) is not { } range || !bySeq.TryGetValue(range.First, out int first) || !bySeq.TryGetValue(range.Last, out int last) || _slots[first].Item.Seq != known.BeforeSeq)
            {
                continue;
            }

            Slot[] covered = _slots[first..(last + 1)];
            if (Array.TrueForAll(covered, slot => slot.InitialRung == Rung.RoundPruned && _coveredBy[slot.Index] < 0))
            {
                string archive = known.State[(known.State.IndexOf(' ', StringComparison.Ordinal) + 1)..];
                Add(covered, Markers.Make(MarkerKind.Catalog, covered[0], known.State, _options, () => _options.Forms.Catalog(Rounds(covered), Bytes(covered), archive, _options.Boundary)));
            }
        }

        Slot[] orphans = [.. _slots.Where(slot => slot.InitialRung == Rung.RoundPruned && _coveredBy[slot.Index] < 0)];
        if (orphans.Length > 0)
        {
            (int rounds, long bytes) = (Rounds(orphans), Bytes(orphans));
            string state = string.Create(CultureInfo.InvariantCulture, $"{rounds}:{bytes}");
            Add(orphans, Markers.Make(MarkerKind.Catalog, orphans[0], state, _options, () => _options.Forms.Catalog(rounds, bytes, null, _options.Boundary)));
        }
    }

    private void Add(Slot[] covered, Marker marker)
    {
        foreach (Slot slot in covered)
        {
            _coveredBy[slot.Index] = _catalogs.Count;
        }

        _catalogs.Add(new Covered(marker, covered, Dropped: false));
    }

    private Marker? FinalCustody()
    {
        Slot[] archived = [.. _slots.Where(static slot => slot.Rung == Rung.SegmentArchived)];
        if (archived.Length == 0)
        {
            return null;
        }

        if (Custody is not null && Custody.Index == archived[0].Index && !Array.Exists(archived, static slot => slot.InitialRung < Rung.SegmentArchived))
        {
            return Custody;
        }

        // What left the view: the custody marker that stood, the catalog markers of rounds archived now, and the messages archived now.
        var lines = new List<(int Index, ArchiveLine Line)>();
        if (Custody is not null)
        {
            lines.Add((Custody.Index, Archive.Line(Custody.BeforeSeq, MarkerKind.Custody, Custody.Form.Message!)));
        }

        lines.AddRange(DroppedCatalogs(archived));
        Archive archive = Archive.Of(_options.Boundary, Archive.Custody, archived[0].Item.Seq, Lines(archived, Rung.SegmentArchived, lines));
        string stretches = Markers.Stretches(_slots, static slot => slot.Rung);
        string state = Markers.StateOf(archived[0].Item.Seq, archived[^1].Item.Seq, archive.ArtifactId);
        return Markers.Make(MarkerKind.Custody, archived[0], state, _options, () => _options.Forms.Custody(stretches, archive.ArtifactId, _options.Boundary), archive);
    }

    /// <summary>The markers of the stretches pruned now and of what remains of a stretch archiving broke: runs of pruned rounds no kept marker covers.</summary>
    private IEnumerable<Marker> NewStretches()
    {
        for (int index = 0; index < _slots.Length; index++)
        {
            if (!Uncovered(_slots[index]))
            {
                continue;
            }

            int end = index;
            while (end + 1 < _slots.Length && Uncovered(_slots[end + 1]))
            {
                end++;
            }

            Slot[] run = _slots[index..(end + 1)];
            index = end;
            Archive archive = Archive.Of(_options.Boundary, Archive.Catalog, run[0].Item.Seq, Lines(run, Rung.RoundPruned, DroppedCatalogs(run)));
            (int rounds, long bytes) = (Rounds(run), Bytes(run));
            yield return Markers.Make(MarkerKind.Catalog, run[0], Markers.StateOf(run[0].Item.Seq, run[^1].Item.Seq, archive.ArtifactId), _options, () => _options.Forms.Catalog(rounds, bytes, archive.ArtifactId, _options.Boundary), archive);
        }
    }

    // Slots are already in branch order. Only sort the former markers, inserting them before any
    // message at the same position, preserving the original marker order when two share a position.
    private ArchiveLine[] Lines(Slot[] slots, Rung rung, IEnumerable<(int Index, ArchiveLine Line)> markers)
    {
        var before = markers.OrderBy(static line => line.Index).ToArray();
        int count = before.Length;
        foreach (Slot slot in slots)
        {
            count += slot.InitialRung < rung && slot.InitialMessage is not null ? 1 : 0;
        }

        var lines = new ArchiveLine[count];
        int at = 0;
        int next = 0;
        foreach (Slot slot in slots)
        {
            if (slot.InitialRung < rung && slot.InitialMessage is { } message)
            {
                while (next < before.Length && before[next].Index <= slot.Index)
                {
                    lines[at++] = before[next++].Line;
                }

                lines[at++] = Archive.Line(slot.Item.Seq, message, _options.Restored);
            }
        }

        while (next < before.Length)
        {
            lines[at++] = before[next++].Line;
        }

        return lines;
    }

    private bool Uncovered(Slot slot) => slot.Rung == Rung.RoundPruned && (_coveredBy[slot.Index] < 0 || _catalogs[_coveredBy[slot.Index]].Dropped);

    /// <summary>The lines of the catalog markers that stood, that no longer stand, and that covered any of <paramref name="slots"/>.</summary>
    private IEnumerable<(int Index, ArchiveLine Line)> DroppedCatalogs(Slot[] slots) =>
        _catalogs.Count == 0 ? [] : slots.Select(slot => _coveredBy[slot.Index]).Where(at => at >= 0 && _catalogs[at].Dropped).Distinct()
            .Select(at => _catalogs[at].Marker).Select(static marker => (marker.Index, Archive.Line(marker.BeforeSeq, MarkerKind.Catalog, marker.Form.Message!)));

    private static int Rounds(Slot[] slots) => slots.Count(static slot => slot.Item is AssistantItem);

    private static long Bytes(Slot[] slots) => slots.Sum(static slot => slot.Item is ResultItem { Stored: { } stored } ? stored.Bytes : 0L);

    /// <summary>A catalog marker that stood, the messages it covered, and whether archiving took it away now.</summary>
    private sealed record Covered(Marker Marker, Slot[] Slots, bool Dropped);
}
