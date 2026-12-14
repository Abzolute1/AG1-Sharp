using Ag1.Setup;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Automation.Peers;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Markup;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Animation;
using Path = Microsoft.UI.Xaml.Shapes.Path;

namespace Ag1.Installer.Views;

/// <summary>
/// A step's mark, 16 px, drawn from paths in the desktop's manner (1.2 px strokes, round ends): waiting is the icon's hexagon in outline,
/// faint; running is that hexagon with the cube's three edges meeting at its centre, as the mark's tesseract shows them; done is a tick;
/// a check that changed nothing is the tick, faint; failed is a cross in the destructive colour; skipped is a short rule; removed is the
/// rule with an arrow back. No glyph of a font is used. While a step runs, its three edges breathe slowly (fading to a quarter and back
/// over three seconds), so that a slow step never looks frozen; with Windows' "Animation effects" off, or <see cref="Motion"/> off, they
/// hold still.
/// </summary>
internal sealed class StepMark : Grid
{
    private const string Hexagon = "M8,2.25 L12.98,5.125 L12.98,10.875 L8,13.75 L3.02,10.875 L3.02,5.125 Z";
    private const string Edges = "M8,8 L8,2.25 M8,8 L3.02,10.875 M8,8 L12.98,10.875";
    private const string Tick = "M4.25,8.25 L6.75,10.75 L11.75,5.25";
    private const string Cross = "M5.25,5.25 L10.75,10.75 M10.75,5.25 L5.25,10.75";
    private const string Rule = "M5,8 L11,8";
    private const string Back = "M4.5,8 L11.5,8 M4.5,8 L6.75,5.75 M4.5,8 L6.75,10.25";

    private readonly Path _path = new()
    {
        StrokeThickness = 1.2,
        StrokeStartLineCap = PenLineCap.Round,
        StrokeEndLineCap = PenLineCap.Round,
        StrokeLineJoin = PenLineJoin.Round,
        Width = 16,
        Height = 16,
    };

    private readonly Path _edges = new()
    {
        StrokeThickness = 1.2,
        StrokeStartLineCap = PenLineCap.Round,
        StrokeEndLineCap = PenLineCap.Round,
        Width = 16,
        Height = 16,
    };

    private readonly Storyboard _breathing = new() { RepeatBehavior = RepeatBehavior.Forever, AutoReverse = true };

    private StepState _state;

    public StepMark()
    {
        Width = 16;
        Height = 16;
        Children.Add(_path);
        Children.Add(_edges);
        var fade = new DoubleAnimation { From = 1, To = 0.25, Duration = new Duration(TimeSpan.FromMilliseconds(1500)), EasingFunction = new SineEase { EasingMode = EasingMode.EaseInOut } };
        Storyboard.SetTarget(fade, _edges);
        Storyboard.SetTargetProperty(fade, "Opacity");
        _breathing.Children.Add(fade);
        AutomationProperties.SetAccessibilityView(this, AccessibilityView.Raw);
        ActualThemeChanged += (_, _) => Show(_state);
        Show(StepState.Waiting);
    }

    /// <summary>Draws the mark of <paramref name="state"/>.</summary>
    public void Show(StepState state)
    {
        (string data, string brush) = state switch
        {
            StepState.Running => (Hexagon, "SetupForegroundBrush"),
            StepState.Done => (Tick, "SetupMutedBrush"),
            StepState.Unchanged => (Tick, "SetupFaintBrush"),
            StepState.Failed => (Cross, "SetupDestructiveBrush"),
            StepState.Skipped => (Rule, "SetupFaintBrush"),
            StepState.Removed => (Back, "SetupSubtleBrush"),
            _ => (Hexagon, "SetupFaintBrush"),
        };
        _path.Data = (Geometry)XamlBindingHelper.ConvertValue(typeof(Geometry), data);
        _state = state;
        _path.Stroke = (Brush)Palette.Of(this, brush);
        _edges.Stroke = _path.Stroke;
        bool running = state == StepState.Running;
        _edges.Data = running ? (Geometry)XamlBindingHelper.ConvertValue(typeof(Geometry), Edges) : null;
        _breathing.Stop();
        _edges.Opacity = 1;
        if (running && Motion && new Windows.UI.ViewManagement.UISettings().AnimationsEnabled)
        {
            _breathing.Begin();
        }
    }

    /// <summary>Whether marks may move at all: off in the picture rig, whose captures wait for the window to stand still.</summary>
    public static bool Motion { get; set; } = true;

    protected override AutomationPeer OnCreateAutomationPeer() => new FrameworkElementAutomationPeer(this);
}
