#if DEBUG
using System.Globalization;
using System.Text;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;

namespace Ag1.Desktop;

/// <summary>
/// A debug build's scroll recorder for the transcript's scroll tests (the scroll fix of 2026-12-04): honoured only in an unseen window
/// (<see cref="UnseenWindow"/>) with <c>AG1S_DESKTOP_SCROLL_PROBE=1</c>. A test writes a command into <c>scroll-probe/command.txt</c> of
/// the data directory; the probe scrolls the transcript from its top to its end in steps, as the command says, and writes every frame
/// it saw (the offset, the extent, the anchor, the realised blocks and where they stand) into <c>scroll-probe/&lt;name&gt;.tsv</c>, then
/// one summary line into <c>scroll-probe/&lt;name&gt;.done</c>. No pointer or key is used: the steps are the scroller's own
/// <c>ChangeView</c>, at once or animated as a wheel's are.
/// </summary>
internal sealed class ScrollProbe
{
    /// <summary>The variable a test sets, to <c>1</c>.</summary>
    public const string Variable = "AG1S_DESKTOP_SCROLL_PROBE";

    private const string Header = "frame\tms\tstep\tasked\toffset\tscrollable\textent\tviewport\tratio\tfollowing\tfirst\tlast\tanchor\ttopIndex\ttopInView\tshift\tshiftIndex\tpassMs\tprobeMs\n";

    private readonly ScrollViewer _scroll;
    private readonly ItemsRepeater _repeater;
    private readonly FollowRule _follow;
    private readonly string _folder;
    private readonly Dictionary<int, double> _tops = [];
    /// <summary>The probes started, held so that neither they nor their timers are collected.</summary>
    private static readonly List<ScrollProbe> Kept = [];

    private Microsoft.UI.Dispatching.DispatcherQueueTimer? _timer;
    private TaskCompletionSource? _frame;
    private bool _rested;
    private bool _running;

    private ScrollProbe(ScrollViewer scroll, ItemsRepeater repeater, FollowRule follow, string folder)
    {
        _scroll = scroll;
        _repeater = repeater;
        _follow = follow;
        _folder = folder;
    }

    /// <summary>Starts the probe when the test asked for it in an unseen window.</summary>
    public static void Start(ScrollViewer scroll, ItemsRepeater repeater, FollowRule follow, string dataDirectory, bool unseen)
    {
        if (!unseen || !string.Equals(Environment.GetEnvironmentVariable(Variable), "1", StringComparison.Ordinal))
        {
            return;
        }

        var probe = new ScrollProbe(scroll, repeater, follow, Path.Combine(dataDirectory, "scroll-probe"));
        Directory.CreateDirectory(probe._folder);
        CompositionTarget.Rendering += (_, _) => probe._frame?.TrySetResult();
        scroll.ViewChanged += (_, args) => probe._rested |= !args.IsIntermediate;
        probe._timer = scroll.DispatcherQueue.CreateTimer();
        probe._timer.Interval = TimeSpan.FromMilliseconds(100);
        probe._timer.Tick += (_, _) => probe.Poll();
        probe._timer.Start();
        Kept.Add(probe);
    }

    private void Poll()
    {
        string command = Path.Combine(_folder, "command.txt");
        if (_running || !File.Exists(command))
        {
            return;
        }

        string[] words = File.ReadAllText(command).Split(' ', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        File.Delete(command);
        if (words.Length < 4)
        {
            return;
        }

        _running = true;
        double number = double.Parse(words[2], CultureInfo.InvariantCulture);
        int count = int.Parse(words[3], CultureInfo.InvariantCulture);
        Task run = string.Equals(words[1], "hold", StringComparison.Ordinal) ? HoldAsync(words[0], number, count) : RunAsync(words[0], words[1], number, count);
        _ = run.ContinueWith(_ => _running = false, TaskScheduler.FromCurrentSynchronizationContext());
    }

    private Task NextFrameAsync()
    {
        _frame = new TaskCompletionSource();
        return _frame.Task;
    }

    /// <summary>Scrolls from the top to the end by <paramref name="step"/> pixels a step: <c>jump</c> at once, <c>animated</c> waiting for each, <c>wheel</c> a new animated step every third frame.</summary>
    private async Task RunAsync(string name, string mode, double step, int most)
    {
        var rows = new StringBuilder(Header);
        var summary = new ScrollProbeSummary();

        // To the top, as the Home key takes a reader there; every step after is a wheel turned down, as the wheel's handler counts it.
        _follow.Reader.Wheel(up: true);
        _scroll.ChangeView(null, 0, null, disableAnimation: true);
        await SettleAsync(rows, summary, -1, 0, 330).ConfigureAwait(true);
        _tops.Clear();
        _ = ProbeTimes.Take();
        ProbeTimes.On = true;
        double asked = 0;
        int atEnd = 0;
        int steps = 0;
        int firstReach = -1;
        bool wheel = string.Equals(mode, "wheel", StringComparison.Ordinal);
        int stuck = 0;
        for (int index = 0; index < most && atEnd < 3 && stuck < 20; index++)
        {
            if (index % 25 == 0)
            {
                await File.WriteAllTextAsync(Path.Combine(_folder, name + ".tsv"), rows.ToString()).ConfigureAwait(true);
            }

            // Every step is asked from where the view stands, as a reader's input is: a fast wheel's step lands before the last has ended.
            (int reference, double before) = TopBlock();
            double room = _scroll.ScrollableHeight - _scroll.VerticalOffset;
            asked = _scroll.VerticalOffset + (wheel ? 2 * step : step);
            _rested = false;
            _follow.Reader.Wheel(up: false);
            _scroll.ChangeView(null, asked, null, disableAnimation: string.Equals(mode, "jump", StringComparison.Ordinal));
            if (wheel)
            {
                for (int frame = 0; frame < 3; frame++)
                {
                    await NextFrameAsync().ConfigureAwait(true);
                    Record(rows, summary, index, asked);
                }
            }
            else
            {
                for (int frame = 0; frame < 120 && !_rested; frame++)
                {
                    await NextFrameAsync().ConfigureAwait(true);
                    Record(rows, summary, index, asked);
                }

                await SettleAsync(rows, summary, index, asked, 45).ConfigureAwait(true);

                // What the reader saw move: the block that was at the view's top, against the step asked (less at the end). A reader who
                // reached the end of a turn still running follows it from there, and sees what streams move.
                if (!_follow.IsFollowing && reference >= 0 && _repeater.TryGetElement(reference) is { } element)
                {
                    double moved = before - (element.TransformToVisual(_scroll).TransformPoint(default).Y);
                    if (!summary.Step(step, Math.Min(step, Math.Max(0, room)), moved) && summary.FirstMismatch is null)
                    {
                        summary.FirstMismatch = string.Create(CultureInfo.InvariantCulture,
                            $" mismatch={index} frame={summary.Frames} ref={reference} step={step:F2} moved={moved:F2} offsetDelta={_scroll.VerticalOffset - asked + step:F2} room={room:F2} gap={_scroll.ScrollableHeight - _scroll.VerticalOffset:F2} top={before:F2} rested={_rested}");
                    }

                    stuck = moved < 1 && room > 1 ? stuck + 1 : 0;
                }
            }

            atEnd = AtEnd() ? atEnd + 1 : 0;
            steps++;
            if (atEnd != 0 && firstReach < 0)
            {
                firstReach = index;
            }
        }

        await SettleAsync(rows, summary, most, asked, 330).ConfigureAwait(true);
        summary.Reached = AtEnd();
        summary.EndState = DescribeEnd(steps, firstReach, atEnd);
        ProbeTimes.On = false;
        await File.WriteAllTextAsync(Path.Combine(_folder, name + ".times"), ProbeTimes.Take()).ConfigureAwait(true);
        await File.WriteAllTextAsync(Path.Combine(_folder, name + ".tsv"), rows.ToString()).ConfigureAwait(true);
        await PublishAsync(name, summary).ConfigureAwait(true);
    }

    private string DescribeEnd(int steps, int firstReach, int atEnd)
    {
        int count = _repeater.ItemsSourceView?.Count ?? 0;
        UIElement? tail = count == 0 ? null : _repeater.TryGetElement(count - 1);
        double clipped = tail is null ? double.NaN : tail.TransformToVisual(_scroll).TransformPoint(default).Y + tail.ActualSize.Y - _scroll.ViewportHeight;
        return string.Create(CultureInfo.InvariantCulture,
            $" steps={steps} firstEnd={firstReach} consecutive={atEnd} followsEnd={_follow.IsFollowing} gap={_scroll.ScrollableHeight - _scroll.VerticalOffset:F2} clipped={clipped:F2} count={count} rested={_rested}");
    }

    /// <summary>
    /// Puts the view at <paramref name="share"/> of the way down at once, as a scroll bar would (1 is "Jump to latest"), lets it settle, then records
    /// <paramref name="frames"/> frames while whatever streams streams: a reader in the middle must see nothing move, one at the end must
    /// stay at the end.
    /// </summary>
    private async Task HoldAsync(string name, double share, int frames)
    {
        var rows = new StringBuilder(Header);
        var summary = new ScrollProbeSummary();
        if (share >= 1)
        {
            _follow.Resume();
        }
        else
        {
            _follow.Reader.Wheel(up: true);
            _scroll.ChangeView(null, _scroll.ScrollableHeight * share, null, disableAnimation: true);
        }

        await SettleAsync(rows, summary, -1, 0, 330).ConfigureAwait(true);
        _tops.Clear();
        for (int frame = 0; frame < frames; frame++)
        {
            await NextFrameAsync().ConfigureAwait(true);
            Record(rows, summary, 0, 0);
            summary.Held(_scroll.ScrollableHeight - _scroll.VerticalOffset, _follow.IsFollowing);
        }

        await File.WriteAllTextAsync(Path.Combine(_folder, name + ".tsv"), rows.ToString()).ConfigureAwait(true);
        await File.WriteAllTextAsync(Path.Combine(_folder, name + ".times"), string.Empty).ConfigureAwait(true);
        await PublishAsync(name, summary).ConfigureAwait(true);
    }

    // The reader takes the presence of .done as permission to read all three files immediately.
    private async Task PublishAsync(string name, ScrollProbeSummary summary)
    {
        string done = Path.Combine(_folder, name + ".done");
        string pending = done + ".part";
        await File.WriteAllTextAsync(pending, summary.ToString()).ConfigureAwait(true);
        File.Move(pending, done, overwrite: true);
    }

    /// <summary>Waits until nothing has moved for three frames, recording each, at most <paramref name="frames"/> frames.</summary>
    private async Task SettleAsync(StringBuilder rows, ScrollProbeSummary summary, int index, double asked, int frames)
    {
        int still = 0;
        string last = string.Empty;
        for (int frame = 0; frame < frames && still < 3; frame++)
        {
            await NextFrameAsync().ConfigureAwait(true);
            string now = Record(rows, summary, index, asked);
            still = string.Equals(now, last, StringComparison.Ordinal) ? still + 1 : 0;
            last = now;
        }
    }

    /// <summary>The block across the view's top, and where its top stands in the view.</summary>
    private (int Index, double Top) TopBlock()
    {
        int children = VisualTreeHelper.GetChildrenCount(_repeater);
        for (int place = 0; place < children; place++)
        {
            var child = (UIElement)VisualTreeHelper.GetChild(_repeater, place);
            int at = _repeater.GetElementIndex(child);
            double top = at < 0 ? 0 : child.TransformToVisual(_scroll).TransformPoint(default).Y;
            if (at >= 0 && top <= 0 && top + child.ActualSize.Y > 0)
            {
                return (at, top);
            }
        }

        return (-1, 0);
    }

    /// <summary>Whether the view is at the end with the last block in view.</summary>
    private bool AtEnd()
    {
        int count = _repeater.ItemsSourceView?.Count ?? 0;
        if (count == 0 || _scroll.VerticalOffset < _scroll.ScrollableHeight - 0.5)
        {
            return false;
        }

        UIElement? last = _repeater.TryGetElement(count - 1);
        if (last is null)
        {
            return false;
        }

        double bottom = last.TransformToVisual(_scroll).TransformPoint(default).Y + last.ActualSize.Y;
        return bottom <= _scroll.ViewportHeight + 1;
    }

    private string Record(StringBuilder rows, ScrollProbeSummary summary, int index, double asked)
    {
        long now = TimeProvider.System.GetTimestamp();
        double ms = summary.LastTicks == 0 ? 0 : TimeProvider.System.GetElapsedTime(summary.LastTicks, now).TotalMilliseconds;
        summary.LastTicks = now;
        int first = int.MaxValue;
        int lastIndex = -1;
        int topIndex = -1;
        double topInView = double.NaN;
        double shift = 0;
        int shifted = -1;
        var tops = new Dictionary<int, double>();
        UIElement content = (UIElement)_scroll.Content;
        int children = VisualTreeHelper.GetChildrenCount(_repeater);
        for (int place = 0; place < children; place++)
        {
            var child = (UIElement)VisualTreeHelper.GetChild(_repeater, place);
            int at = _repeater.GetElementIndex(child);
            if (at < 0)
            {
                continue;
            }

            first = Math.Min(first, at);
            lastIndex = Math.Max(lastIndex, at);
            double top = child.TransformToVisual(content).TransformPoint(default).Y;
            tops[at] = top;
            double inView = top - _scroll.VerticalOffset;

            // A block the reader can see that moved within the content (one in the cache region out of sight is not counted).
            bool seen = inView < _scroll.ViewportHeight && inView + child.ActualSize.Y > 0;
            if (seen && _tops.TryGetValue(at, out double before) && Math.Abs(top - before) > shift)
            {
                (shift, shifted) = (Math.Abs(top - before), at);
            }

            if (inView <= 0 && inView + child.ActualSize.Y > 0)
            {
                (topIndex, topInView) = (at, inView);
            }
        }

        _tops.Clear();
        foreach ((int at, double top) in tops)
        {
            _tops[at] = top;
        }

        int anchor = _scroll.CurrentAnchor is UIElement held ? _repeater.GetElementIndex(held) : -2;
        summary.Add(index, ms, _scroll.VerticalOffset, asked, shift, topIndex, topInView);
        string state = string.Create(
            CultureInfo.InvariantCulture,
            $"{_scroll.VerticalOffset:F1}\t{_scroll.ScrollableHeight:F1}\t{_scroll.ExtentHeight:F1}\t{_scroll.ViewportHeight:F1}\t{_scroll.VerticalAnchorRatio}\t{_follow.IsFollowing}\t{(first == int.MaxValue ? -1 : first)}\t{lastIndex}\t{anchor}\t{topIndex}\t{topInView:F1}\t{shift:F1}\t{shifted}");
        // The layout's own passes since the last frame, and this recording's own cost, so that a slow frame can be told apart.
        double passes = ProbeTimes.TakePasses();
        double probe = TimeProvider.System.GetElapsedTime(now).TotalMilliseconds;
        rows.Append(CultureInfo.InvariantCulture, $"{summary.Frames}\t{ms:F2}\t{index}\t{asked:F1}\t{state}\t{passes:F2}\t{probe:F2}\n");
        return state;
    }
}
#endif
