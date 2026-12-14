using System.Numerics;
using Ag1.Desktop.Presentation.Spinner;
using Microsoft.UI.Composition;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Automation.Peers;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Hosting;
using Microsoft.UI.Xaml.Media;
using Color = Windows.UI.Color;

namespace Ag1.Desktop.Spinner;

/// <summary>
/// The app's mark of a model at work (the owner's "the tesseract will be our spinner", 2026-12-03): the app icon's tesseract, drawn as
/// 32 lines on the composition layer and moved by the window's one <see cref="SpinnerClock"/>, so every spinner on screen moves in step.
/// Corners are placed once a frame by the pure <see cref="TesseractLayout"/> and every line that ends at a corner is given that same point;
/// lines have one weight in whole device pixels and round ends, so a joint is one clean dot. The lightest tone is the primary text colour
/// and the darkest the tertiary grey, read from the theme's brushes, so it follows the theme. It moves only while it is loaded, shown
/// (itself and every ancestor), in view, its window shown and not minimised, and motion is allowed; otherwise it shows the rest pose,
/// the icon's, still, and nothing ticks for it. It is decoration: the words beside it say what is happening.
/// </summary>
internal sealed class TesseractSpinner : Panel
{
    /// <summary>Room drawn around the box, so that a line's round end at the very edge is never cut.</summary>
    private const float Bleed = 4;

    private readonly TesseractLayout _layout = new();
    private readonly CompositionLineGeometry[] _lines = new CompositionLineGeometry[TesseractFigure.EdgeCount];
    private readonly CompositionSpriteShape[] _shapes = new CompositionSpriteShape[TesseractFigure.EdgeCount];
    private readonly CompositionColorBrush[] _inks = new CompositionColorBrush[TesseractFigure.EdgeCount];
    private ShapeVisual? _visual;
    private AppWindow? _window;
    private XamlRoot? _root;
    private bool _shown = true;
    private bool _inView = true;
    private bool _parked;

    public TesseractSpinner()
    {
        Width = 16;
        Height = 16;
        IsHitTestVisible = false;
        AutomationProperties.SetAccessibilityView(this, AccessibilityView.Raw);
        Loaded += (_, _) => Join();
        Unloaded += (_, _) => Leave();
        SizeChanged += (_, _) =>
        {
            Fit();
            SpinnerClock.Refresh();
        };
        EffectiveViewportChanged += OnViewport;
        _ = RegisterPropertyChangedCallback(VisibilityProperty, (_, _) => SpinnerClock.Refresh());
    }

    /// <summary>
    /// The side of the box the figure is drawn in, centred on the spinner; NaN for the spinner's own size. A 16 px box on a 12 px
    /// spinner takes the place a 12 px mark had, so the line around it does not move, and draws over the 2 px around it.
    /// </summary>
    public double Box
    {
        get;
        set
        {
            field = value;
            Fit();
            SpinnerClock.Refresh();
        }
    } = double.NaN;

    /// <summary>Device pixels per unit where it is drawn: the display's scale times the app's interface size.</summary>
    internal double DeviceScale { get; private set; } = 1;

    /// <summary>Whether it may move now: loaded, shown with all its ancestors, in view, and its window shown and not minimised.</summary>
    internal bool Active => IsLoaded && Visibility == Visibility.Visible && _shown && _inView && HostVisible;

    private bool HostVisible =>
        _root is { IsHostVisible: true }
        && (_window is null || (_window.IsVisible && _window.Presenter is not OverlappedPresenter { State: OverlappedPresenterState.Minimized }));

    /// <summary>The spinner's own side.</summary>
    private double Own
    {
        get
        {
            double side = Math.Min(double.IsNaN(Width) ? ActualWidth : Width, double.IsNaN(Height) ? ActualHeight : Height);
            return side > 0 ? side : 16;
        }
    }

    /// <summary>The side of the box drawn in.</summary>
    private double Side => double.IsNaN(Box) || Box <= 0 ? Own : Box;

    /// <summary>Draws <paramref name="figure"/>, posed, from <paramref name="dark"/> for the darkest tone to <paramref name="light"/> for the lightest.</summary>
    internal void Draw(TesseractFigure figure, Color dark, Color light)
    {
        if (_visual is null)
        {
            return;
        }

        _layout.Place(figure, Side, DeviceScale);
        float thickness = (float)_layout.Thickness;
        ReadOnlySpan<TesseractEdge> edges = figure.Edges;
        ReadOnlySpan<TesseractPoint> points = _layout.Points;
        for (int index = 0; index < edges.Length; index++)
        {
            // The lines are kept darkest first, so the lighter lie over the darker; each slot takes the edge of its place in that order.
            TesseractEdge edge = edges[index];
            TesseractPoint a = points[edge.A];
            TesseractPoint b = points[edge.B];
            _lines[index].Start = new Vector2((float)a.X, (float)a.Y);
            _lines[index].End = new Vector2((float)b.X, (float)b.Y);
            _shapes[index].StrokeThickness = thickness;
            _inks[index].Color = Blend(dark, light, edge.Ink);
        }
    }

    /// <summary>Walks up from the spinner: whether every ancestor is shown, and the scale it is drawn at. False when it moved, so it parks.</summary>
    internal bool Recheck()
    {
        bool shown = true;
        double scale = XamlRoot?.RasterizationScale ?? 1;
        for (DependencyObject? at = VisualTreeHelper.GetParent(this); at is not null; at = VisualTreeHelper.GetParent(at))
        {
            if (at is UIElement { Visibility: Visibility.Collapsed })
            {
                shown = false;
            }

            if (at is Theming.ScaleHost host)
            {
                scale *= host.Factor;
            }
        }

        scale = scale > 0 ? scale : 1;
        if (scale != DeviceScale)
        {
            DeviceScale = scale;
            Fit();
        }

        _shown = shown;
        Park(!shown);
        return shown;
    }

    protected override AutomationPeer OnCreateAutomationPeer() => new FrameworkElementAutomationPeer(this);

    private static Color Blend(Color dark, Color light, double ink) => Color.FromArgb(
        byte.MaxValue,
        (byte)Math.Round(dark.R + ((light.R - dark.R) * ink)),
        (byte)Math.Round(dark.G + ((light.G - dark.G) * ink)),
        (byte)Math.Round(dark.B + ((light.B - dark.B) * ink)));

    private void Join()
    {
        Build();
        _root = XamlRoot;
        if (_root is not null)
        {
            _root.Changed += OnRootChanged;
            if (_root.ContentIslandEnvironment is { } island)
            {
                _window = AppWindow.GetFromWindowId(island.AppWindowId);
                if (_window is not null)
                {
                    _window.Changed += OnWindowChanged;
                }
            }
        }

        _ = Recheck();
        Fit();
        SpinnerClock.Join(this);
    }

    private void Leave()
    {
        SpinnerClock.Leave(this);
        Park(false);
        if (_root is not null)
        {
            _root.Changed -= OnRootChanged;
            _root = null;
        }

        if (_window is not null)
        {
            _window.Changed -= OnWindowChanged;
            _window = null;
        }
    }

    /// <summary>Makes the 32 lines once: each its own geometry and its own ink, round at both ends.</summary>
    private void Build()
    {
        if (_visual is not null)
        {
            return;
        }

        Compositor compositor = ElementCompositionPreview.GetElementVisual(this).Compositor;
        _visual = compositor.CreateShapeVisual();
        for (int index = 0; index < _shapes.Length; index++)
        {
            _lines[index] = compositor.CreateLineGeometry();
            _inks[index] = compositor.CreateColorBrush();
            _shapes[index] = compositor.CreateSpriteShape(_lines[index]);
            _shapes[index].StrokeBrush = _inks[index];
            _shapes[index].StrokeStartCap = CompositionStrokeCap.Round;
            _shapes[index].StrokeEndCap = CompositionStrokeCap.Round;
            _shapes[index].StrokeLineJoin = CompositionStrokeLineJoin.Round;
            _shapes[index].Offset = new Vector2(Bleed);
            _visual.Shapes.Add(_shapes[index]);
        }

        ElementCompositionPreview.SetElementChildVisual(this, _visual);
    }

    private void Fit()
    {
        if (_visual is not null)
        {
            // The box is centred on the spinner, moved by whole device pixels so that the corners' corrections still land on pixels.
            float side = (float)Side;
            float inset = (float)(Math.Round((Own - Side) / 2 * DeviceScale, MidpointRounding.AwayFromZero) / DeviceScale);
            _visual.Size = new Vector2(side + (2 * Bleed));
            _visual.Offset = new Vector3(inset - Bleed, inset - Bleed, 0);
        }
    }

    private void OnRootChanged(XamlRoot sender, XamlRootChangedEventArgs args)
    {
        _ = Recheck();
        SpinnerClock.Refresh();
    }

    private void OnWindowChanged(AppWindow sender, AppWindowChangedEventArgs args)
    {
        if (args.DidVisibilityChange || args.DidPresenterChange)
        {
            SpinnerClock.Refresh();
        }
    }

    /// <summary>Out of the scrolled view, it stops; scrolled back, it moves again. Only a clear miss counts as out of view.</summary>
    private void OnViewport(FrameworkElement sender, EffectiveViewportChangedEventArgs args)
    {
        Windows.Foundation.Rect view = args.EffectiveViewport;
        bool known = view.Width >= 0 && view.Height >= 0 && !double.IsInfinity(view.Width) && !double.IsInfinity(view.Height);
        bool inView = !known || (view.X < ActualWidth + Bleed && view.X + view.Width > -Bleed && view.Y < ActualHeight + Bleed && view.Y + view.Height > -Bleed);
        if (inView != _inView)
        {
            _inView = inView;
            SpinnerClock.Refresh();
        }
    }

    /// <summary>Hidden by an ancestor, it waits for a layout pass to look again, rather than for frames.</summary>
    private void Park(bool park)
    {
        if (park == _parked)
        {
            return;
        }

        _parked = park;
        if (park)
        {
            LayoutUpdated += OnLayout;
        }
        else
        {
            LayoutUpdated -= OnLayout;
        }
    }

    private void OnLayout(object? sender, object args)
    {
        if (Recheck())
        {
            SpinnerClock.Refresh();
        }
    }
}
