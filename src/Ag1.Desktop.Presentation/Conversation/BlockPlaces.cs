namespace Ag1.Desktop.Presentation.Conversation;

/// <summary>
/// Where each block of the transcript stands, for its layout (the scroll fix of 2026-12-04): the height each block had when it was last
/// measured at the column's width, remembered by block, and a calm estimate only for a block never measured. Blocks stand one under the
/// other from zero, with <see cref="Spacing"/> between them; the origin never moves. What changes a place is only a block's own height:
/// measured for the first time, measured again because its content changed, or the column's width changed. An estimate is taken once,
/// when the block arrives, and is then left alone while the block is above what was laid out, so that nothing above the reader moves
/// unless a block there was really measured; blocks below what was laid out follow the estimate as it learns, which moves only the end.
/// </summary>
public sealed class BlockPlaces
{
    /// <summary>The estimate before any block was measured: one line of a row and its padding.</summary>
    public const double FirstEstimate = 40;

    /// <summary>The smallest and largest estimate: one tall block must not make every unseen block tall.</summary>
    public const double LeastEstimate = 24;

    /// <summary>The largest estimate.</summary>
    public const double MostEstimate = 240;

    private readonly List<Place> _places = [];
    private readonly List<double> _tops = [];
    private int _validTops;
    private double _measuredSum;
    private int _measuredCount;

    /// <summary>Places for blocks with <paramref name="spacing"/> pixels between them.</summary>
    public BlockPlaces(double spacing)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(spacing);
        Spacing = spacing;
    }

    /// <summary>The gap between two blocks.</summary>
    public double Spacing { get; }

    /// <summary>How many blocks there are.</summary>
    public int Count => _places.Count;

    /// <summary>The estimate a block never measured is given: the mean of the measured ones, kept between the bounds.</summary>
    public double Estimate => _measuredCount == 0 ? FirstEstimate : Math.Clamp(_measuredSum / _measuredCount, LeastEstimate, MostEstimate);

    /// <summary>The height of everything: the last block's bottom.</summary>
    public double Extent => Count == 0 ? 0 : Top(Count - 1) + _places[^1].Height;

    /// <summary>Block <paramref name="index"/>'s top.</summary>
    public double Top(int index)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(index);
        ArgumentOutOfRangeException.ThrowIfGreaterThanOrEqual(index, Count);
        while (_validTops <= index)
        {
            int at = _validTops;
            double top = at == 0 ? 0 : _tops[at - 1] + _places[at - 1].Height + Spacing;
            if (at < _tops.Count)
            {
                _tops[at] = top;
            }
            else
            {
                _tops.Add(top);
            }

            _validTops++;
        }

        return _tops[index];
    }

    /// <summary>Block <paramref name="index"/>'s height, measured or estimated.</summary>
    public double Height(int index) => _places[index].Height;

    /// <summary>Whether block <paramref name="index"/>'s height was measured at the column's present width.</summary>
    public bool IsMeasured(int index) => _places[index].Measured;

    /// <summary>The block that holds <paramref name="y"/>, or the one after the gap it falls in; the last block for a point past the end.</summary>
    public int IndexAt(double y)
    {
        if (Count == 0)
        {
            return -1;
        }

        int low = 0;
        int high = Count - 1;
        while (low < high)
        {
            int middle = low + ((high - low) / 2);
            if (Top(middle) + Height(middle) + Spacing <= y)
            {
                low = middle + 1;
            }
            else
            {
                high = middle;
            }
        }

        return low;
    }

    /// <summary><paramref name="count"/> blocks arrived at <paramref name="index"/>, at the present estimate.</summary>
    public void Insert(int index, int count)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(count);
        double estimate = Estimate;
        _places.InsertRange(index, Enumerable.Range(0, count).Select(_ => new Place(null, estimate, Measured: false)));
        Moved(index);
    }

    /// <summary><paramref name="count"/> blocks from <paramref name="index"/> left.</summary>
    public void Remove(int index, int count)
    {
        for (int at = index; at < index + count; at++)
        {
            Forget(_places[at]);
        }

        _places.RemoveRange(index, count);
        Moved(index);
    }

    /// <summary>
    /// The blocks are now <paramref name="blocks"/>: a block seen before keeps its height, by identity, and a new one takes the estimate.
    /// </summary>
    public void Reset(IReadOnlyList<object> blocks)
    {
        ArgumentNullException.ThrowIfNull(blocks);
        var known = new Dictionary<object, Place>(ReferenceEqualityComparer.Instance);
        foreach (Place place in _places)
        {
            if (place.Block is { } block)
            {
                known[block] = place;
            }
        }

        double estimate = Estimate;
        _places.Clear();
        _measuredSum = 0;
        _measuredCount = 0;
        foreach (object block in blocks)
        {
            Place place = known.TryGetValue(block, out Place kept) ? kept : new Place(null, estimate, Measured: false);
            _places.Add(place);
            Tally(place);
        }

        Moved(0);
    }

    /// <summary>
    /// Block <paramref name="index"/>, which is <paramref name="block"/>, measured <paramref name="height"/> high. True when that moved
    /// what stands after it.
    /// </summary>
    public bool Measured(int index, object block, double height)
    {
        ArgumentNullException.ThrowIfNull(block);
        Place before = _places[index];
        Forget(before);
        var after = new Place(block, Math.Max(0, height), Measured: true);
        _places[index] = after;
        Tally(after);
        bool moved = !before.Height.Equals(after.Height);
        if (moved)
        {
            Moved(index + 1);
        }

        return moved;
    }

    /// <summary>
    /// The column's width changed: every height measured is now only the best guess for its block, kept as its estimate until the block
    /// is measured again.
    /// </summary>
    public void Rewidth()
    {
        for (int index = 0; index < Count; index++)
        {
            _places[index] = _places[index] with { Measured = false };
        }
    }

    /// <summary>
    /// After a layout pass that laid out blocks up to <paramref name="last"/>: the blocks after it that were never measured take the
    /// present estimate, which moves nothing but the end. True when the end moved.
    /// </summary>
    public bool Learn(int last)
    {
        double estimate = Estimate;
        int first = -1;
        for (int index = Math.Max(0, last + 1); index < Count; index++)
        {
            Place place = _places[index];
            if (place.Block is null && !place.Height.Equals(estimate))
            {
                _places[index] = place with { Height = estimate };
                first = first < 0 ? index : first;
            }
        }

        if (first >= 0)
        {
            Moved(first + 1);
        }

        return first >= 0;
    }

    private void Tally(Place place)
    {
        if (place.Block is not null)
        {
            _measuredSum += place.Height;
            _measuredCount++;
        }
    }

    private void Forget(Place place)
    {
        if (place.Block is not null)
        {
            _measuredSum -= place.Height;
            _measuredCount--;
        }
    }

    private void Moved(int from) => _validTops = Math.Min(_validTops, Math.Max(0, from));

    /// <summary>A block's height; <c>Block</c> is set once it was measured, at any width, and only then counts towards the estimate.</summary>
    private readonly record struct Place(object? Block, double Height, bool Measured);
}
