using System.Numerics;
using Ag1.Setup.Art;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Automation.Peers;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Windows.Foundation;
using Color = Windows.UI.Color;
using Path = Microsoft.UI.Xaml.Shapes.Path;

namespace Ag1.Installer.Views;

/// <summary>
/// The art panel: one <see cref="ArtDrawing"/>, each of its four strengths of ink one path of hairlines exactly one device pixel wide,
/// so the lines are as fine and as sharp at 150 % as at 100 %. The ink is the theme's text colour at four low opacities; under a contrast
/// theme nothing is drawn. It is decoration, hidden from assistive technology.
/// </summary>
internal sealed class ArtView : Grid
{
    /// <summary>The opacities of the four strengths on a dark ground, then on a light one.</summary>
    private static readonly double[][] Strengths = [[0.075, 0.13, 0.22, 0.36], [0.085, 0.14, 0.24, 0.40]];

    private readonly Path[] _layers = new Path[ArtDrawing.Tiers];
    private ArtDrawing? _drawing;
    private Size _drawn;

    public ArtView()
    {
        IsHitTestVisible = false;
        AutomationProperties.SetAccessibilityView(this, AccessibilityView.Raw);
        for (int tier = 0; tier < _layers.Length; tier++)
        {
            _layers[tier] = new Path { StrokeLineJoin = PenLineJoin.Round, StrokeStartLineCap = PenLineCap.Flat, StrokeEndLineCap = PenLineCap.Flat };
            Children.Add(_layers[tier]);
        }

        SizeChanged += (_, _) => Redraw();
        ActualThemeChanged += (_, _) => Paint();
        Loaded += (_, _) =>
        {
            if (XamlRoot is { } root)
            {
                root.Changed += (_, _) => Paint();
            }

            Redraw();
        };
    }

    /// <summary>The candidate drawn.</summary>
    public ArtKind Kind
    {
        get;
        set
        {
            field = value;
            _drawing = null;
            Redraw();
        }
    }

    /// <summary>The extra scale an ancestor draws at (the rig's emulated display scale), times the display's own.</summary>
    public double ExtraScale
    {
        get;
        set
        {
            field = value;
            Paint();
        }
    } = 1;

    protected override AutomationPeer OnCreateAutomationPeer() => new FrameworkElementAutomationPeer(this);

    private void Redraw()
    {
        if (ActualWidth <= 0 || ActualHeight <= 0)
        {
            return;
        }

        var size = new Size(ActualWidth, ActualHeight);
        if (_drawing is null || _drawn != size)
        {
            _drawing = ArtDrawing.Draw(Kind, (float)size.Width, (float)size.Height);
            _drawn = size;
            for (int tier = 0; tier < _layers.Length; tier++)
            {
                _layers[tier].Data = Geometry(_drawing.OfTier(tier));
            }
        }

        Paint();
    }

    private void Paint()
    {
        bool shown = !Palette.HighContrast && (bool)Palette.Of(this, "SetupArtShown");
        Visibility = shown ? Visibility.Visible : Visibility.Collapsed;
        if (!shown)
        {
            return;
        }

        var ink = (Color)Palette.Of(this, "SetupInkColor");
        double[] opacity = Strengths[ActualTheme == ElementTheme.Light ? 1 : 0];
        double device = (XamlRoot?.RasterizationScale ?? 1) * ExtraScale;
        for (int tier = 0; tier < _layers.Length; tier++)
        {
            _layers[tier].StrokeThickness = 1 / device;
            _layers[tier].Stroke = new SolidColorBrush(Color.FromArgb((byte)Math.Round(255 * opacity[tier]), ink.R, ink.G, ink.B));
        }
    }

    private static PathGeometry Geometry(IEnumerable<ArtStroke> strokes)
    {
        var geometry = new PathGeometry();
        foreach (ArtStroke stroke in strokes)
        {
            Vector2[] points = stroke.Points;
            var figure = new PathFigure { StartPoint = new Point(points[0].X, points[0].Y), IsClosed = false, IsFilled = false };
            if (points.Length == 2)
            {
                figure.Segments.Add(new LineSegment { Point = new Point(points[1].X, points[1].Y) });
            }
            else
            {
                var line = new PolyLineSegment();
                for (int index = 1; index < points.Length; index++)
                {
                    line.Points.Add(new Point(points[index].X, points[index].Y));
                }

                figure.Segments.Add(line);
            }

            geometry.Figures.Add(figure);
        }

        return geometry;
    }
}
