using System.Numerics;
using System.Runtime.InteropServices;
using Microsoft.UI.Composition;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Hosting;
using Microsoft.UI.Xaml.Media;

namespace Ag1.Desktop.Views.Transcript;

/// <summary>
/// The soft band of light that travels through the running line's letters (D-P8-65; the owner's detail of 2026-12-04): the text rests
/// in the muted grey and a wide band, about a third of the line, brightest in its middle near the theme's foreground and fading softly
/// to both sides, passes left to right once every <see cref="Pass"/>. Only the letters are lit: the band is a gradient seen through the
/// text's own alpha mask, drawn by the composition layer over the text, so it costs no layout and no work on the UI thread per frame.
/// The band's travel is one animated number; the line's width and the band's are numbers beside it that the composition layer reads,
/// so a count that widens the line never restarts the pass. Nothing moves when motion is off. Any failure takes the band away and
/// leaves the plain text.
/// </summary>
internal sealed class Shimmer
{
    /// <summary>One pass of the band and its rest before the next.</summary>
    public static readonly TimeSpan Pass = TimeSpan.FromSeconds(2);

    /// <summary>The band's share of the line's width.</summary>
    private const float Share = 1f / 3f;

    /// <summary>The narrowest band, so that a one-word line still shows a soft band rather than a hard stripe.</summary>
    private const float Narrowest = 40f;

    /// <summary>Where the band's light falls across it, from its left edge to its right, and how strong it is there.</summary>
    private static readonly (float At, float Alpha)[] Light = [(0f, 0f), (0.15f, 0.08f), (0.32f, 0.42f), (0.5f, 0.92f), (0.68f, 0.42f), (0.85f, 0.08f), (1f, 0f)];

    private readonly FrameworkElement _host;
    private readonly TextBlock _text;
    private long _colourToken = -1;
    private SpriteVisual? _sprite;
    private CompositionLinearGradientBrush? _gradient;
    private CompositionMaskBrush? _brush;
    private CompositionPropertySet? _travel;

    /// <summary>A band over <paramref name="text"/>, its visual hung on <paramref name="host"/>, which holds the text at its origin.</summary>
    public Shimmer(FrameworkElement host, TextBlock text)
    {
        (_host, _text) = (host, text);
        _text.SizeChanged += (_, _) => Guard(Fit);
        _host.ActualThemeChanged += (_, _) => Guard(Colour);
    }

    /// <summary>Whether the band is shown now.</summary>
    public bool IsOn => _sprite is not null;

    /// <summary>Shows the band while <paramref name="wanted"/> and motion is on and the text is on screen, or takes it away.</summary>
    public void Want(bool wanted)
    {
        if (wanted && Motion.Enabled && _text.IsLoaded)
        {
            if (_sprite is null)
            {
                Guard(Start);
            }

            return;
        }

        Stop();
    }

    /// <summary>The text's letters changed: the band follows them.</summary>
    public void Relit()
    {
        if (_sprite is not null)
        {
            Guard(Mask);
        }
    }

    private void Start()
    {
        Compositor compositor = ElementCompositionPreview.GetElementVisual(_host).Compositor;
        _gradient = compositor.CreateLinearGradientBrush();
        _gradient.MappingMode = CompositionMappingMode.Absolute;
        _gradient.ExtendMode = CompositionGradientExtendMode.Clamp;
        _brush = compositor.CreateMaskBrush();
        _brush.Source = _gradient;
        _sprite = compositor.CreateSpriteVisual();
        _sprite.Brush = _brush;

        _travel = compositor.CreatePropertySet();
        _travel.InsertScalar("Progress", 0f);
        _travel.InsertScalar("Width", 0f);
        _travel.InsertScalar("Band", Narrowest);
        Colour();
        Mask();
        Fit();
        MotionMoves.Sweep(_travel, _gradient, Pass);
        ElementCompositionPreview.SetElementChildVisual(_host, _sprite);
        if (Ui.Brush("Ag1ForegroundBrush") is SolidColorBrush lit)
        {
            // A theme chosen in Settings copies its colours into the shared brushes: the band follows while it shows.
            _colourToken = lit.RegisterPropertyChangedCallback(SolidColorBrush.ColorProperty, (_, _) => Guard(Colour));
        }
    }

    /// <summary>Takes the band away; the plain text stays.</summary>
    public void Stop()
    {
        if (_sprite is null)
        {
            return;
        }

        try
        {
            if (_colourToken >= 0 && Ui.Brush("Ag1ForegroundBrush") is SolidColorBrush lit)
            {
                lit.UnregisterPropertyChangedCallback(SolidColorBrush.ColorProperty, _colourToken);
            }

            ElementCompositionPreview.SetElementChildVisual(_host, null);
            _sprite.Brush = null;
            _travel?.StopAnimation("Progress");
            _gradient?.StopAnimation(nameof(CompositionGradientBrush.Offset));
            _sprite.Dispose();
            _brush?.Dispose();
            _gradient?.Dispose();
            _travel?.Dispose();
        }
        catch (Exception failed) when (Failed(failed))
        {
            // Already gone with the window: nothing is left to take away.
        }
        finally
        {
            (_sprite, _brush, _gradient, _travel, _colourToken) = (null, null, null, null, -1);
        }
    }

    /// <summary>The text's own alpha, the only place the band's light shows. The text's mask is the text's: it is never disposed here.</summary>
    private void Mask()
    {
        if (_brush is not null)
        {
            _brush.Mask = _text.GetAlphaMask();
        }
    }

    /// <summary>The band's colours, from the theme's foreground: transparent at its edges, nearly the foreground at its middle.</summary>
    private void Colour()
    {
        if (_gradient is null || Ui.Brush("Ag1ForegroundBrush") is not SolidColorBrush lit)
        {
            return;
        }

        Compositor compositor = _gradient.Compositor;
        _gradient.ColorStops.Clear();
        foreach ((float at, float alpha) in Light)
        {
            Windows.UI.Color colour = Windows.UI.Color.FromArgb((byte)MathF.Round(alpha * 255f), lit.Color.R, lit.Color.G, lit.Color.B);
            _gradient.ColorStops.Add(compositor.CreateColorGradientStop(at, colour));
        }
    }

    /// <summary>The band over the text as it is now: its size, and the width the band travels.</summary>
    private void Fit()
    {
        if (_sprite is null || _gradient is null || _travel is null)
        {
            return;
        }

        float width = (float)_text.ActualWidth;
        float height = (float)_text.ActualHeight;
        float band = MathF.Max(width * Share, Narrowest);
        _sprite.Size = new Vector2(width, height);
        _gradient.EndPoint = new Vector2(band, 0f);
        _travel.InsertScalar("Width", width);
        _travel.InsertScalar("Band", band);
        Mask();
    }

    private void Guard(Action step)
    {
        try
        {
            step();
        }
        catch (Exception failed) when (Failed(failed))
        {
            Stop();
        }
    }

    /// <summary>The failures the composition layer reports: each leaves the plain text.</summary>
    private static bool Failed(Exception failed) =>
        failed is COMException or ArgumentException or InvalidOperationException or ObjectDisposedException or InvalidCastException or NotSupportedException;
}
