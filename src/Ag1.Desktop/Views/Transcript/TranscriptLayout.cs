using System.Collections.Specialized;
using Ag1.Desktop.Presentation.Conversation;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Windows.Foundation;

namespace Ag1.Desktop.Views.Transcript;

/// <summary>
/// The transcript's layout (the scroll fix of 2026-12-04): its blocks one under the other, each at the place <see cref="BlockPlaces"/>
/// keeps, laying out only those near the view. It replaces the stack layout, which placed every block it had not laid out from the
/// mean height of the last hundred it had, and moved its origin whenever that mean changed: in a transcript whose blocks run from one
/// line to many screens, the view jumped by thousands of pixels as the reader scrolled, and its end moved under the reader. Here a block
/// measured once keeps its height until it is measured again, the origin is always zero, and only a block's own new height moves what
/// stands after it, which the scroller's anchor absorbs.
/// </summary>
internal sealed class TranscriptLayout : VirtualizingLayout
{
    private readonly BlockPlaces _places;
    private readonly List<(int Index, UIElement Element)> _laid = [];
    private double _width = double.NaN;

    /// <summary>A layout with <paramref name="spacing"/> pixels between blocks.</summary>
    public TranscriptLayout(double spacing)
    {
        _places = new BlockPlaces(spacing);
    }

    protected override void InitializeForContextCore(VirtualizingLayoutContext context)
    {
        ArgumentNullException.ThrowIfNull(context);
        Reset(context);
    }

    protected override void UninitializeForContextCore(VirtualizingLayoutContext context)
    {
        _places.Reset([]);
        _laid.Clear();
    }

    protected override void OnItemsChangedCore(VirtualizingLayoutContext context, object source, NotifyCollectionChangedEventArgs args)
    {
        ArgumentNullException.ThrowIfNull(context);
        ArgumentNullException.ThrowIfNull(args);
        switch (args.Action)
        {
            case NotifyCollectionChangedAction.Add:
                _places.Insert(args.NewStartingIndex, args.NewItems?.Count ?? 0);
                break;
            case NotifyCollectionChangedAction.Remove:
                _places.Remove(args.OldStartingIndex, args.OldItems?.Count ?? 0);
                break;
            case NotifyCollectionChangedAction.Replace:
            case NotifyCollectionChangedAction.Move:
                _places.Remove(args.OldStartingIndex, args.OldItems?.Count ?? 0);
                _places.Insert(args.NewStartingIndex, args.NewItems?.Count ?? 0);
                break;
            case NotifyCollectionChangedAction.Reset:
            default:
                Reset(context);
                break;
        }

        InvalidateMeasure();
    }

    protected override Size MeasureOverride(VirtualizingLayoutContext context, Size availableSize)
    {
        ArgumentNullException.ThrowIfNull(context);
#if DEBUG
        long started = TimeProvider.System.GetTimestamp();
        Size size = MeasureBlocks(context, availableSize);
        ProbeTimes.Add("pass measure", TimeProvider.System.GetElapsedTime(started).TotalMilliseconds);
        return size;
#else
        return MeasureBlocks(context, availableSize);
#endif
    }

    protected override Size ArrangeOverride(VirtualizingLayoutContext context, Size finalSize)
    {
#if DEBUG
        long started = TimeProvider.System.GetTimestamp();
#endif
        foreach ((int index, UIElement element) in _laid)
        {
            element.Arrange(new Rect(0, _places.Top(index), finalSize.Width, _places.Height(index)));
        }

#if DEBUG
        ProbeTimes.Add("pass arrange", TimeProvider.System.GetElapsedTime(started).TotalMilliseconds);
#endif
        return finalSize;
    }

    private Size MeasureBlocks(VirtualizingLayoutContext context, Size availableSize)
    {
        if (_places.Count != context.ItemCount)
        {
            Reset(context);
        }

        double width = double.IsFinite(availableSize.Width) ? availableSize.Width : _width;
        if (!width.Equals(_width))
        {
            _places.Rewidth();
            _width = width;
        }

        _laid.Clear();
        int count = _places.Count;
        if (count == 0)
        {
            return new Size(0, 0);
        }

        // The blocks that meet the realisation window, measured from the first down; a block measured to a new height moves those
        // after it at once, so the walk sees each block where it now stands.
        Rect window = context.RealizationRect;
        var available = new Size(double.IsFinite(width) ? width : double.PositiveInfinity, double.PositiveInfinity);
        int first = _places.IndexAt(Math.Max(0, window.Y));
        int last = first - 1;
        for (int index = first; index < count && (index == first || _places.Top(index) <= window.Y + window.Height); index++)
        {
            Lay(context, index, available);
            last = index;
        }

        // A block asked for by name, such as the change the Changes panel reviews, is laid out wherever it is, so that it can be brought
        // into view.
        int asked = context.RecommendedAnchorIndex;
        if (asked >= 0 && asked < count && (asked < first || asked > last))
        {
            Lay(context, asked, available);
        }

        _ = _places.Learn(last);
        double widest = double.IsFinite(width) ? width : _laid.Count == 0 ? 0 : _laid.Max(static laid => laid.Element.DesiredSize.Width);
        return new Size(widest, _places.Extent);
    }

    private void Lay(VirtualizingLayoutContext context, int index, Size available)
    {
        UIElement element = context.GetOrCreateElementAt(index);
#if DEBUG
        long started = TimeProvider.System.GetTimestamp();
        element.Measure(available);
        ProbeTimes.Add("measure " + context.GetItemAt(index).GetType().Name, TimeProvider.System.GetElapsedTime(started).TotalMilliseconds);
#else
        element.Measure(available);
#endif
        _ = _places.Measured(index, context.GetItemAt(index), element.DesiredSize.Height);
        _laid.Add((index, element));
    }

    private void Reset(VirtualizingLayoutContext context)
    {
        var blocks = new object[context.ItemCount];
        for (int index = 0; index < blocks.Length; index++)
        {
            blocks[index] = context.GetItemAt(index);
        }

        _places.Reset(blocks);
    }
}
