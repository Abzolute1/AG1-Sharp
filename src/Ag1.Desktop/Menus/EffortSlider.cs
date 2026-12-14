using Ag1.Desktop.Presentation.Design;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation.Peers;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Shapes;

namespace Ag1.Desktop.Menus;

/// <summary>
/// The effort slider of the model menu (v11, stage D), drawn as the approved design draws it: one 12 px line, its filled part solid
/// in the foreground with nothing drawn on it, a 4 px grey dot at each stop the slider has not reached, and a round 20 px knob. It has
/// exactly the stops the model supports. Left and Right (and Down and Up) move one stop, Home and End go to the ends, a click or a drag
/// picks the nearest stop; the knob glides in 80 ms through <see cref="Motion"/>. UI Automation reads it as a slider whose range is the
/// stops and whose value text is the level's name.
/// </summary>
internal sealed class EffortSlider : UserControl
{
    private const double Line = 12;
    private const double Knob = 20;
    private const double Inset = 8;

    private readonly Canvas _canvas = new() { Height = Knob };
    private readonly Border _track = new() { Height = Line, CornerRadius = new CornerRadius(Line / 2) };
    private readonly Border _cap = new() { Width = Line, Height = Line, CornerRadius = new CornerRadius(Line / 2) };
    private readonly Rectangle _bar = new() { Height = Line };
    private readonly Ellipse _shade = new() { Width = Knob + 2, Height = Knob + 2 };
    private readonly Ellipse _knob = new() { Width = Knob, Height = Knob };
    private readonly List<Ellipse> _dots = [];
    private bool _dragging;

    public EffortSlider(IReadOnlyList<string> names, int index)
    {
        ArgumentNullException.ThrowIfNull(names);
        Names = names;
        Index = Math.Clamp(index, 0, Math.Max(0, names.Count - 1));
        Height = Knob;
        IsTabStop = true;
        UseSystemFocusVisuals = true;
        FocusVisualMargin = new Thickness(-4);
        CornerRadius = new CornerRadius(10);
        Background = Brush("Ag1TransparentBrush");
        _track.Background = Brush("Ag1StrongBorderBrush");
        Canvas.SetTop(_track, (Knob - Line) / 2);
        _canvas.Children.Add(_track);
        foreach (string _ in names)
        {
            var dot = new Ellipse { Width = 4, Height = 4, Fill = Brush("Ag1SubtleForegroundBrush") };
            Canvas.SetTop(dot, (Knob - 4) / 2);
            _dots.Add(dot);
            _canvas.Children.Add(dot);
        }

        // The filled part lies over the dots, so a stop the slider has reached shows none.
        _cap.Background = Brush("Ag1ForegroundBrush");
        _bar.Fill = Brush("Ag1ForegroundBrush");
        Canvas.SetTop(_cap, (Knob - Line) / 2);
        Canvas.SetTop(_bar, (Knob - Line) / 2);
        Canvas.SetLeft(_bar, Line / 2);
        _shade.Fill = Brush("Ag1ShadeBrush");
        Canvas.SetTop(_shade, 0);
        _knob.Fill = Brush("Ag1ForegroundBrush");
        _canvas.Children.Add(_cap);
        _canvas.Children.Add(_bar);
        _canvas.Children.Add(_shade);
        _canvas.Children.Add(_knob);
        Content = _canvas;
        SizeChanged += (_, _) => Place(animate: false);
    }

    /// <summary>The stops' names, lowest first.</summary>
    public IReadOnlyList<string> Names { get; }

    /// <summary>The stop the slider is at.</summary>
    public int Index { get; private set; }

    /// <summary>The stop's name, the slider's value in words.</summary>
    public string ValueText => Names.Count == 0 ? string.Empty : Names[Index];

    /// <summary>The slider moved to a stop, by key, pointer or UI Automation.</summary>
    public Action<int>? Moved { get; set; }

    /// <summary>A stop was settled on: at once for a key or UI Automation, when the pointer lets go for a drag.</summary>
    public Action<int>? Committed { get; set; }

    /// <summary>Moves to stop <paramref name="index"/>, says so, and settles on it unless a drag is still under way.</summary>
    public void MoveTo(int index, bool commit)
    {
        int next = Math.Clamp(index, 0, Math.Max(0, Names.Count - 1));
        if (next != Index)
        {
            int before = Index;
            Index = next;
            Place(animate: true);
            Moved?.Invoke(next);
            if (FrameworkElementAutomationPeer.FromElement(this) is EffortSliderPeer peer)
            {
                peer.Changed(before, next, Names[before], Names[next]);
            }
        }

        if (commit)
        {
            Committed?.Invoke(Index);
        }
    }

    protected override AutomationPeer OnCreateAutomationPeer() => new EffortSliderPeer(this);

    protected override void OnKeyDown(KeyRoutedEventArgs e)
    {
        ArgumentNullException.ThrowIfNull(e);
        if (KeySteps.SliderMove(Index, Names.Count, e.Key.ToString()) is int next)
        {
            MoveTo(next, commit: true);
            e.Handled = true;
            return;
        }

        base.OnKeyDown(e);
    }

    protected override void OnPointerPressed(PointerRoutedEventArgs e)
    {
        ArgumentNullException.ThrowIfNull(e);
        _dragging = CapturePointer(e.Pointer);
        _ = Focus(FocusState.Pointer);
        MoveTo(Nearest(e), commit: false);
        e.Handled = true;
    }

    protected override void OnPointerMoved(PointerRoutedEventArgs e)
    {
        ArgumentNullException.ThrowIfNull(e);
        if (_dragging)
        {
            MoveTo(Nearest(e), commit: false);
            e.Handled = true;
        }
    }

    protected override void OnPointerReleased(PointerRoutedEventArgs e)
    {
        ArgumentNullException.ThrowIfNull(e);
        if (_dragging)
        {
            _dragging = false;
            ReleasePointerCapture(e.Pointer);
            MoveTo(Nearest(e), commit: true);
            e.Handled = true;
        }
    }

    protected override void OnPointerCaptureLost(PointerRoutedEventArgs e)
    {
        if (_dragging)
        {
            _dragging = false;
            Committed?.Invoke(Index);
        }
    }

    private int Nearest(PointerRoutedEventArgs e) => KeySteps.NearestStop(e.GetCurrentPoint(this).Position.X, Inset, ActualWidth - Inset, Names.Count);

    /// <summary>Lays the line, the dots and the knob out for the width it has; the knob and the filled part glide to a new stop.</summary>
    private void Place(bool animate)
    {
        double width = ActualWidth;
        if (width <= 0)
        {
            return;
        }

        _track.Width = width;
        for (int stop = 0; stop < _dots.Count; stop++)
        {
            Canvas.SetLeft(_dots[stop], KeySteps.StopAt(stop, _dots.Count, Inset, width - Inset) - 2);
        }

        double centre = KeySteps.StopAt(Index, Names.Count, Inset, width - Inset);
        double full = width - Line;
        _bar.Width = full;
        _bar.CenterPoint = new System.Numerics.Vector3(0, 0, 0);
        float scale = (float)Math.Max(0, (centre - (Line / 2)) / full);
        float knob = (float)(centre - (Knob / 2));
        Canvas.SetLeft(_knob, 0);
        Canvas.SetLeft(_shade, -1);
        MotionMoves.Glide(_knob, _shade, knob, _bar, scale, animate);
    }

    private static Brush Brush(string key) => (Brush)Application.Current.Resources[key];
}
