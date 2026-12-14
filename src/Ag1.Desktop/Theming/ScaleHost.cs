using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Windows.Foundation;

namespace Ag1.Desktop.Theming;

/// <summary>
/// The interface size (Settings → Appearance, 2026-12-03): one scale at the window's root, so text, rows, controls and spacing grow and
/// shrink together. Its one child is laid out in a space the scale smaller (or larger) than the window and drawn scaled to fill it, and
/// it is rasterised at the scale it is drawn at, so text stays crisp rather than stretched. The scale moves in steps of 5 %
/// (<see cref="Presentation.Design.Appearance.ScaleStep"/>), which keeps layout rounding even. Pointer and keyboard input follow the
/// drawn element, since a render transform is part of hit testing.
/// </summary>
internal sealed class ScaleHost : Panel
{
    private readonly ScaleTransform _transform = new();
    private double _scale = 1;

    public ScaleHost()
    {
        Loaded += (_, _) =>
        {
            if (XamlRoot is { } root)
            {
                root.Changed += (_, _) => Rasterise();
            }

            Rasterise();
        };
    }

    /// <summary>The factor the child is drawn at: 1 at 100 %.</summary>
    public double Factor
    {
        get => _scale;
        set
        {
            double scale = Math.Clamp(value, 0.5, 2);
            if (scale == _scale)
            {
                return;
            }

            _scale = scale;
            Rasterise();
            InvalidateMeasure();
            InvalidateArrange();
        }
    }

    protected override Size MeasureOverride(Size availableSize)
    {
        if (Child is not { } child)
        {
            return default;
        }

        // As large as the child drawn at the scale, within what is offered: a window's root is given the whole window either way, and a
        // menu's content asks for no more than it shows.
        child.Measure(new Size(Divide(availableSize.Width), Divide(availableSize.Height)));
        return new Size(Math.Min(availableSize.Width, child.DesiredSize.Width * _scale), Math.Min(availableSize.Height, child.DesiredSize.Height * _scale));
    }

    protected override Size ArrangeOverride(Size finalSize)
    {
        if (Child is { } child)
        {
            child.RenderTransform = _transform;
            _transform.ScaleX = _scale;
            _transform.ScaleY = _scale;
            child.Arrange(new Rect(0, 0, finalSize.Width / _scale, finalSize.Height / _scale));
        }

        return finalSize;
    }

    private UIElement? Child => Children.Count > 0 ? Children[0] : null;

    private double Divide(double length) => double.IsInfinity(length) ? length : length / _scale;

    /// <summary>Draws the child at the pixels it covers on screen: the display's own scale times the interface size.</summary>
    private void Rasterise()
    {
        if (Child is { } child && XamlRoot is { } root)
        {
            child.RasterizationScale = root.RasterizationScale * _scale;
        }
    }
}
