using Ag1.Desktop.Presentation.Conversation;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Automation.Peers;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Documents;
using Microsoft.UI.Xaml.Media;
using Windows.Foundation;

namespace Ag1.Desktop.Views.Transcript;

/// <summary>
/// The window of the newest reasoning while the model thinks (row D-P8-123; the owner, 2026-12-05: "the thinking area needs to consist
/// of 4-5 whole lines with line 6 being faded and not scrolling"): five whole lines of the newest words, the newest at the bottom, and the
/// next older line above them fading to clear (<see cref="ThinkingWindow"/>). It is as tall as its lines, a whole number of them, and has
/// no scrollbar: it lays out a tail of the reasoning that starts where one of its laid-out lines starts, so the lines wrap exactly as they
/// did and text is only ever added to them, and it drops whole lines from the tail's top once there are more than it needs, so a long
/// reasoning costs the few lines it shows. New words are gathered for <see cref="Every"/> and then laid out once. When the bottom line
/// wraps, the lines move up one line height with the app's short ease, the fade staying on the window's edge; with motion off, in a step.
/// The fade is the text's own colour going clear, so it holds on any background. UI Automation reads it as text whose name is the tail.
/// </summary>
internal sealed class ThinkingWindowView : Panel
{
    /// <summary>How long new words are gathered before the window lays them out: a few frames, so a fast model's tokens land together.</summary>
    private static readonly TimeSpan Every = TimeSpan.FromMilliseconds(50);

    private const string Colour = "Ag1MutedForegroundBrush";

    /// <summary>Room beside the lines a band leaves for a glyph that reaches past the text's box, such as an italic's tail.</summary>
    private const double Overhang = 4;

    private readonly TextBlock _text = Ui.Text("Ag1TextUi");
    private readonly Run _run = new();
    private readonly TextBlock _faded = Ui.Text("Ag1TextUi");
    private readonly Run _fadedRun = new();
    private readonly TextBlock _probe = Ui.Text("Ag1TextUi", "Ag");
    private readonly TranslateTransform _shift = new();
    private readonly TranslateTransform _fadedShift = new();

    /// <summary>
    /// The fade, from clear to the text's colour across a line. WinUI maps a text's gradient brush to each of its lines' boxes (and draws
    /// no text with an absolute mapping), so the faded line is drawn from a second copy of the tail painted with it, seen only through
    /// the faded line's band; the first copy, in the plain colour, is seen through the rest of the window.
    /// </summary>
    private readonly LinearGradientBrush _fade = new() { MappingMode = BrushMappingMode.RelativeToBoundingBox };
    private readonly GradientStop _clear = new() { Offset = 0 };
    private readonly GradientStop _full = new() { Offset = 1 };
    private readonly RectangleGeometry _clip = new();
    private readonly RectangleGeometry _plainClip = new();
    private readonly RectangleGeometry _fadedClip = new();
    private ThinkingBlock? _block;
    private DispatcherQueueTimer? _timer;
    private long _colourToken = -1;
    private int _anchor = -1;
    private string? _pending;
    private string _shown = string.Empty;
    private int _lines;
    private int _dropped;
    private int _top = -1;
    private double _pitch = 18;
    private double _width = -1;
    private double _slide;
    private double _slideFrom;
    private TimeSpan? _slideStart;
    private bool _sliding;
    private bool _saying;

    public ThinkingWindowView()
    {
        foreach ((TextBlock copy, Run run, TranslateTransform shift, RectangleGeometry clip) in (ReadOnlySpan<(TextBlock, Run, TranslateTransform, RectangleGeometry)>)[(_text, _run, _shift, _plainClip), (_faded, _fadedRun, _fadedShift, _fadedClip)])
        {
            copy.TextWrapping = TextWrapping.Wrap;
            copy.IsTextSelectionEnabled = false;
            copy.Inlines.Clear();
            copy.Inlines.Add(run);
            copy.RenderTransform = shift;
            copy.Clip = clip;
        }

        _text.Foreground = Plain;
        _faded.Foreground = _fade;
        _faded.Visibility = Visibility.Collapsed;
        _probe.Opacity = 0;
        _probe.TextWrapping = TextWrapping.NoWrap;
        foreach (TextBlock part in (TextBlock[])[_text, _faded, _probe])
        {
            part.IsHitTestVisible = false;
            AutomationProperties.SetAccessibilityView(part, AccessibilityView.Raw);
        }

        // Clear at the window's edge, full at the faded line's other edge.
        (double clear, double full) = ThinkingWindow.Across();
        (_fade.StartPoint, _fade.EndPoint) = (new Point(0, clear), new Point(0, full));
        _fade.GradientStops.Add(_clear);
        _fade.GradientStops.Add(_full);
        Children.Add(_probe);
        Children.Add(_text);
        Children.Add(_faded);
        Clip = _clip;
        Coloured();
        Loaded += (_, _) =>
        {
            if (_colourToken < 0 && Plain is SolidColorBrush plain)
            {
                // A theme chosen in Settings copies its colours into the shared brushes: the fade follows.
                _colourToken = plain.RegisterPropertyChangedCallback(SolidColorBrush.ColorProperty, (_, _) => Coloured());
            }

            Coloured();
            Soon();
        };
        Unloaded += (_, _) =>
        {
            if (_colourToken >= 0 && Plain is SolidColorBrush plain)
            {
                plain.UnregisterPropertyChangedCallback(SolidColorBrush.ColorProperty, _colourToken);
                _colourToken = -1;
            }

            _timer?.Stop();
            Settle();
        };
    }

    private static Brush Plain => Ui.Brush(Colour);

    /// <summary>Shows the newest lines of <paramref name="block"/>, or, with null, nothing: the window is collapsed or lets its block go.</summary>
    public void Follow(ThinkingBlock? block)
    {
        if (ReferenceEquals(block, _block))
        {
            return;
        }

        _block = block;
        Restart();
        if (block is null)
        {
            _timer?.Stop();
            (_shown, _run.Text, _fadedRun.Text) = (string.Empty, string.Empty, string.Empty);
            AutomationProperties.SetName(this, string.Empty);
        }
        else
        {
            Soon();
        }
    }

    /// <summary>Words were added to the reasoning: they show at the next gathering.</summary>
    public void More() => Soon();

    /// <summary>The reasoning was replaced, not added to: the window takes its tail afresh.</summary>
    public void Replaced()
    {
        Restart();
        Soon();
    }

    protected override AutomationPeer OnCreateAutomationPeer() => new WindowPeer(this);

    protected override Size MeasureOverride(Size availableSize)
    {
        _probe.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
        if (_probe.DesiredSize.Height > 0)
        {
            _pitch = _probe.DesiredSize.Height;
        }

        double width = availableSize.Width;
        bool resized = Math.Abs(width - _width) > 0.5;
        _width = width;
        if (_block is not { } block)
        {
            _text.Measure(new Size(0, 0));
            _faded.Measure(new Size(0, 0));
            (_lines, _top) = (0, -1);
            return new Size(0, 0);
        }

        if (_anchor < 0)
        {
            Anchor(block, width);
            Soon();
        }
        else if (_pending is { } next)
        {
            Lay(next);
        }

        _pending = null;
        _text.Measure(new Size(width, double.PositiveInfinity));
        int lines = _shown.Length == 0 ? 0 : ThinkingWindow.Lines(_text.DesiredSize.Height, _pitch);
        if (lines < ThinkingWindow.Shown && _anchor > 0)
        {
            // Wider now, or a tail cut too short: reach back far enough to fill the window again. The lines wrap anew, as on any resize.
            Anchor(block, width);
            _text.Measure(new Size(width, double.PositiveInfinity));
            lines = _shown.Length == 0 ? 0 : ThinkingWindow.Lines(_text.DesiredSize.Height, _pitch);
            resized = true;
        }

        // The pitch of the laid-out lines themselves: a one-line probe's height can differ from it by a fraction of a pixel, which the lines
        // above the window would add up into a visible shift.
        if (lines > 0)
        {
            _pitch = _text.DesiredSize.Height / lines;
        }

        int top = _dropped + ThinkingWindow.Above(lines);
        int moved = resized ? 0 : ThinkingWindow.SlideLines(_top, top);
        if (moved > 0 && Motion.Enabled && IsLoaded)
        {
            Slide(moved);
        }
        else if (resized || top != _top)
        {
            Settle();
        }

        (_lines, _top) = (lines, top);

        // The faded copy is laid out only while a line fades: before that the window costs one layout of its tail.
        bool faded = ThinkingWindow.IsFaded(lines);
        _faded.Visibility = faded ? Visibility.Visible : Visibility.Collapsed;
        _faded.Measure(faded ? new Size(width, double.PositiveInfinity) : new Size(0, 0));
        return new Size(double.IsFinite(width) ? width : _text.DesiredSize.Width, ThinkingWindow.Height(lines) * _pitch);
    }

    protected override Size ArrangeOverride(Size finalSize)
    {
        double above = ThinkingWindow.Above(_lines) * _pitch;
        _probe.Arrange(new Rect(0, 0, 0, 0));
        var laid = new Rect(0, -above, finalSize.Width, Math.Max(_text.DesiredSize.Height, _lines * _pitch));
        _text.Arrange(laid);
        _faded.Arrange(laid);
        _clip.Rect = new Rect(0, 0, finalSize.Width, finalSize.Height);
        Paint();
        if (!_saying && !string.Equals(AutomationProperties.GetName(this), _shown, StringComparison.Ordinal))
        {
            // Said once the layout pass is over, so whoever reads the words also finds the lines they fill.
            _saying = DispatcherQueue.TryEnqueue(() =>
            {
                _saying = false;
                Said(_shown);
            });
        }

        return finalSize;
    }

    /// <summary>The next gathering of new words, unless one is due.</summary>
    private void Soon()
    {
        if (_block is null || !IsLoaded)
        {
            return;
        }

        if (_timer is null)
        {
            _timer = DispatcherQueue.CreateTimer();
            _timer.Interval = Every;
            _timer.IsRepeating = false;
            _timer.Tick += (_, _) => Gather();
        }

        if (!_timer.IsRunning)
        {
            _timer.Start();
        }
    }

    /// <summary>Lays out what arrived since the last gathering, after dropping the lines above those it keeps.</summary>
    private void Gather()
    {
        if (_block is not { } block || _anchor < 0)
        {
            InvalidateMeasure();
            return;
        }

        bool trimmed = _pending is null && Trim(block);
        if (_anchor < 0)
        {
            return;
        }

        string next = ThinkingWindow.Text(block.From(_anchor));
        if (trimmed || !string.Equals(next, _shown, StringComparison.Ordinal))
        {
            _pending = next;
            InvalidateMeasure();
        }
    }

    /// <summary>
    /// Drops the laid-out lines above the window and the line kept over it once there are more than <see cref="ThinkingWindow.MostLaidOut"/>:
    /// the tail then starts where a laid-out line starts, so every line below wraps as it did.
    /// </summary>
    private bool Trim(ThinkingBlock block)
    {
        if (_lines <= ThinkingWindow.MostLaidOut || _shown.Length == 0)
        {
            return false;
        }

        int drop = _lines - ThinkingWindow.Kept;
        int start = LineStart(drop);
        if (start <= 0 || start >= _shown.Length)
        {
            if (_lines > 4 * ThinkingWindow.MostLaidOut)
            {
                // The lines could not be read: a fresh tail, so the window never lays out more than it must.
                Restart();
            }

            return false;
        }

        _anchor += ThinkingWindow.RawIndex(block.From(_anchor), start);
        _dropped += drop;
        return true;
    }

    /// <summary>The index in the shown tail of the first character on laid-out line <paramref name="line"/>, counted from 0; 0 if unknown.</summary>
    private int LineStart(int line)
    {
        try
        {
            TextPointer origin = _run.ContentStart;
            double first = origin.GetCharacterRect(LogicalDirection.Forward).Y;
            double wanted = first + ((line - 0.5) * _pitch);
            (int low, int high) = (0, _shown.Length);
            while (low < high)
            {
                int middle = (low + high) / 2;
                double y = origin.GetPositionAtOffset(middle, LogicalDirection.Forward).GetCharacterRect(LogicalDirection.Forward).Y;
                if (y >= wanted)
                {
                    high = middle;
                }
                else
                {
                    low = middle + 1;
                }
            }

            return low;
        }
        catch (Exception unread) when (unread is ArgumentException or InvalidOperationException or System.Runtime.InteropServices.COMException)
        {
            return 0;
        }
    }

    /// <summary>Chooses a tail certain to fill the window at <paramref name="width"/>, from the start of a word, and lays it out.</summary>
    private void Anchor(ThinkingBlock block, double width)
    {
        int budget = ThinkingWindow.Budget(width, _text.FontSize);
        int from = Math.Max(0, block.Length - (4 * budget) - 64);
        string raw = block.From(from);
        _anchor = from + ThinkingWindow.TailStart(raw, budget);
        (_dropped, _top) = (0, -1);
        Lay(ThinkingWindow.Text(raw.AsSpan(_anchor - from)));
    }

    private void Lay(string text)
    {
        if (!string.Equals(text, _run.Text, StringComparison.Ordinal))
        {
            (_run.Text, _fadedRun.Text) = (text, text);
        }

        _shown = text;
    }

    /// <summary>The window's tail for UI Automation: a screen reader reads the newest reasoning as the block's text.</summary>
    private void Said(string text)
    {
        string before = AutomationProperties.GetName(this);
        if (string.Equals(before, text, StringComparison.Ordinal))
        {
            return;
        }

        AutomationProperties.SetName(this, text);
        if (AutomationPeer.ListenerExists(AutomationEvents.PropertyChanged) && FrameworkElementAutomationPeer.FromElement(this) is { } peer)
        {
            peer.RaisePropertyChangedEvent(AutomationElementIdentifiers.NameProperty, before, text);
        }
    }

    private void Restart()
    {
        (_anchor, _pending, _dropped, _top) = (-1, null, 0, -1);
        Settle();
        InvalidateMeasure();
    }

    /// <summary>The lines move up by <paramref name="moved"/>: they start that far below their place and ease into it.</summary>
    private void Slide(int moved)
    {
        _slideFrom = Math.Min(_slide + (moved * _pitch), ThinkingWindow.LongestSlide * _pitch);
        _slide = _slideFrom;
        _slideStart = null;
        Paint();
        if (!_sliding)
        {
            CompositionTarget.Rendering += OnFrame;
            _sliding = true;
            Motion.Began();
        }
    }

    /// <summary>Ends a move at once: the lines stand in their place.</summary>
    private void Settle()
    {
        if (_sliding)
        {
            CompositionTarget.Rendering -= OnFrame;
            _sliding = false;
        }

        (_slide, _slideStart) = (0, null);
        Paint();
    }

    private void OnFrame(object? sender, object args)
    {
        if (args is not RenderingEventArgs frame || !Motion.Enabled)
        {
            Settle();
            return;
        }

        _slideStart ??= frame.RenderingTime;
        double progress = (frame.RenderingTime - _slideStart.Value) / ThinkingWindow.Slide;
        if (progress >= 1)
        {
            Settle();
            return;
        }

        _slide = _slideFrom * (1 - ThinkingWindow.Ease(progress));
        Paint();
    }

    /// <summary>
    /// Puts both copies where the lines stand, <see cref="_slide"/> below their place while they move, and shows each through its band of
    /// the window: the faded copy through the faded line's, the plain copy through the rest. The bands stay on the window while the text
    /// moves under them.
    /// </summary>
    private void Paint()
    {
        (_shift.Y, _fadedShift.Y) = (_slide, _slide);
        double width = Math.Max(0, _width is > 0 && double.IsFinite(_width) ? _width : ActualWidth);
        double height = ThinkingWindow.Height(_lines) * _pitch;

        // A clip is in the copy's own coordinates, which stand above the window by the lines above it and move with the slide.
        double local = (ThinkingWindow.Above(_lines) * _pitch) - _slide;
        (double Top, double Bottom) plain = (0, height);
        if (ThinkingWindow.Band(_lines, _pitch) is { } band)
        {
            _fadedClip.Rect = new Rect(-Overhang, band.Top + local, width + (2 * Overhang), band.Bottom - band.Top);
            plain = band.Top <= 0 ? (band.Bottom, height) : (0, band.Top);
        }

        _plainClip.Rect = new Rect(-Overhang, plain.Top + local, width + (2 * Overhang), Math.Max(0, plain.Bottom - plain.Top));
    }

    private void Coloured()
    {
        if (Plain is SolidColorBrush plain)
        {
            Windows.UI.Color colour = plain.Color;
            _clear.Color = Windows.UI.Color.FromArgb(0, colour.R, colour.G, colour.B);
            _full.Color = colour;
        }
    }

    /// <summary>The window as UI Automation sees it: text, named by its tail, with nothing under it.</summary>
    private sealed class WindowPeer(ThinkingWindowView owner) : FrameworkElementAutomationPeer(owner)
    {
        protected override AutomationControlType GetAutomationControlTypeCore() => AutomationControlType.Text;

        protected override string GetClassNameCore() => nameof(ThinkingWindowView);

        protected override bool IsControlElementCore() => true;

        protected override bool IsContentElementCore() => true;

        protected override IList<AutomationPeer> GetChildrenCore() => [];
    }
}
