using Ag1.Desktop.Presentation.Conversation;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;

namespace Ag1.Desktop;

/// <summary>
/// Whether the transcript follows what arrives (AC-6.12; plan revision 87, design notes C32; v11 stage B; the scroll
/// fix of 2026-12-04, plan revision 149). While it follows, the view's bottom is its anchor, so what streams stays in view without a
/// frame's lag, and a block that folds above it moves nothing. The moment the reader scrolls up, by wheel, bar, touch or key, it lets go:
/// the view's top is then its anchor, so content that grows or folds above the reader's place does not move what they read, and "Jump to
/// latest" shows at the foot. Reaching the end again, or the jump, follows again. What decides is <see cref="Following"/>: a change of the
/// view that the layout made while keeping the reader's place, with no hand of the reader on it, is never taken for the reader's.
/// </summary>
internal sealed class FollowRule
{
    private readonly ScrollViewer _scroll;
    private readonly UIElement _jump;
    private readonly ReaderInput _reader;
    private readonly Following _state = new();
    private double _extent;
    private double _viewport;
    private bool _layoutPending;
    private int _moment;
    private int _traces;

    private void Record(string mode, double target = -1)
    {
        if (_traces++ < 350 && System.Environment.GetEnvironmentVariable("AG1S_TEST_LAYOUT") is { Length: > 0 } file)
        {
            string fields = string.Create(System.Globalization.CultureInfo.InvariantCulture, $"{System.TimeProvider.System.GetTimestamp()} {mode} {_state.IsFollowing} pending={_layoutPending} input={Hand()} reflow={ContentChanged()} y={_scroll.VerticalOffset:F1} target={target:F1} max={_scroll.ScrollableHeight:F1} h={_scroll.ExtentHeight:F1} last={_extent:F1}\n");
            System.IO.File.AppendAllText(file, fields);
        }
    }

    public FollowRule(ScrollViewer scroll, FrameworkElement column, ButtonBase jump)
    {
        ArgumentNullException.ThrowIfNull(scroll);
        ArgumentNullException.ThrowIfNull(column);
        ArgumentNullException.ThrowIfNull(jump);
        _scroll = scroll;
        _jump = jump;
        _reader = new ReaderInput(scroll);
        _reader.Up += (_, _) => ReadEarlier();
        scroll.AnchorRequested += KeepReaderPosition;
        scroll.ViewChanging += (_, args) =>
        {
            Record("moving", args.FinalView.VerticalOffset);
            if (_state.Moving(args.FinalView.VerticalOffset, _scroll.ScrollableHeight, Hand(), ContentChanged()))
            {
                Apply();
            }
        };
        scroll.ViewChanged += (_, args) =>
        {
            if (args.IsIntermediate)
            {
                return;
            }

            Record("settled");
            if (_state.Settled(_scroll.VerticalOffset, _scroll.ScrollableHeight, Hand(), ContentChanged()))
            {
                Apply();
            }
            else
            {
                Show();
            }

            // A virtualized column can shrink without SizeChanged firing. WinUI first clamps
            // to the shorter extent, then applies the same bottom-anchor shift again. Keep
            // both notifications inside this layout pass. A real scroll still takes priority.
            if (_state.IsFollowing && !Hand() && _scroll.ExtentHeight < _extent - 0.5)
            {
                QueueEnd();
            }

            _extent = _scroll.ExtentHeight;
            _viewport = _scroll.ViewportHeight;
            _moment = _reader.Count;
        };
        column.SizeChanged += (_, _) => Arrived();
        scroll.SizeChanged += (_, _) => Arrived();
        jump.Click += (_, _) => Resume();
        Anchor();
    }

    /// <summary>Whether the view follows what arrives.</summary>
    public bool IsFollowing => _state.IsFollowing;

    /// <summary>The reader's hand on the view, which the reconnection's restore also asks.</summary>
    public ReaderInput Reader => _reader;

    /// <summary>The reader sent a message, or opened another session: the view returns to the end and follows again.</summary>
    public void Resume()
    {
        Record("resume");
        _ = _state.Resume();
        _moment = _reader.Count;
        Apply();
        Arrived();
    }

    /// <summary>The reader chose an earlier item. Release the bottom anchor before its row expands or a queued follow runs.</summary>
    public void ReadEarlier()
    {
        Record("up");
        if (_state.ReaderWentUp())
        {
            Apply();
        }
    }

    /// <summary>Puts a reader who was reading back at <paramref name="offset"/>, after a reconnection read the conversation again.</summary>
    public void Restore(double offset)
    {
        ReadEarlier();
        _scroll.ChangeView(null, Math.Min(offset, _scroll.ScrollableHeight), null, disableAnimation: true);
    }

    /// <summary>Something new arrived: the view moves only for a reader who is following.</summary>
    public void Arrived()
    {
        Record("arrived");
        if (!_state.IsFollowing)
        {
            Show();
            return;
        }

        QueueEnd();
        ToEnd();
    }

    private void QueueEnd()
    {
        if (!_layoutPending)
        {
            // A virtualized answer can be measured twice when a picture or an inline
            // progress indicator arrives. Use the settled viewport for the final offset.
            _layoutPending = _scroll.DispatcherQueue.TryEnqueue(Microsoft.UI.Dispatching.DispatcherQueuePriority.Low, () =>
            {
                Record("later");
                if (_state.IsFollowing && !Hand())
                {
                    ToEnd();
                }

                _layoutPending = false;
            });
        }
    }

    private bool Hand() => _reader.Since(_moment) || _reader.Pressed;

    private bool ContentChanged() => _layoutPending || Math.Abs(_scroll.ExtentHeight - _extent) > 0.5
        || Math.Abs(_scroll.ViewportHeight - _viewport) > 0.5;

    private void Apply()
    {
        Anchor();
        Show();
    }

    /// <summary>The bottom anchors the view of a reader who follows, the top that of one who reads.</summary>
    private void Anchor() => _scroll.VerticalAnchorRatio = _state.IsFollowing ? 1 : 0;

    // A tall, still growing answer can start well above the viewport. The next block's top may
    // then be closer to the viewport edge. Anchoring that block would move the reader by one
    // line every time another line is appended to the answer they are reading.
    private void KeepReaderPosition(ScrollViewer scroll, AnchorRequestedEventArgs args)
    {
        if (_state.IsFollowing || scroll.Content is not UIElement content)
        {
            return;
        }

        double offset = scroll.VerticalOffset;
        foreach (UIElement candidate in args.AnchorCandidates)
        {
            double top = candidate.TransformToVisual(content).TransformPoint(default).Y - offset;
            if (top <= 0 && top + candidate.ActualSize.Y > 0)
            {
                args.Anchor = candidate;
                return;
            }
        }
    }

    private void Show()
    {
        bool shown = !_state.IsFollowing && _scroll.ScrollableHeight > 0;
        if (shown && _jump.Visibility == Visibility.Collapsed)
        {
            _jump.Visibility = Visibility.Visible;
            Motion.FadeIn(_jump);
        }
        else if (!shown)
        {
            _jump.Visibility = Visibility.Collapsed;
        }
    }

    private void ToEnd() => _scroll.ChangeView(null, _scroll.ScrollableHeight, null, disableAnimation: true);
}
