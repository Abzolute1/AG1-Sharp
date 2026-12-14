using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Windows.Foundation;

namespace Ag1.Installer.Views;

/// <summary>
/// The window's root, as the desktop's interface size is (its <c>ScaleHost</c>): one scale over everything, the child laid out the
/// scale smaller and drawn scaled to fill, and rasterised at the pixels it covers, so text and lines stay crisp. At 1 it changes
/// nothing; in a sandbox the rig sets the scale it asks for over the display's own (1.5 on a 125 % display draws as a 150 % one
/// would; 0.8 there draws as 100 %), without changing the display.
/// </summary>
internal sealed class ScaleRoot : Panel
{
    private readonly ScaleTransform _transform = new();

    public ScaleRoot()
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

    /// <summary>The factor the child is drawn at.</summary>
    public double Factor
    {
        get;
        set
        {
            field = Math.Clamp(value, 0.5, 2);
            Rasterise();
            InvalidateMeasure();
            InvalidateArrange();
        }
    } = 1;

    protected override Size MeasureOverride(Size availableSize)
    {
        if (Child is not { } child)
        {
            return default;
        }

        child.Measure(new Size(Divide(availableSize.Width), Divide(availableSize.Height)));
        return new Size(Math.Min(availableSize.Width, child.DesiredSize.Width * Factor), Math.Min(availableSize.Height, child.DesiredSize.Height * Factor));
    }

    protected override Size ArrangeOverride(Size finalSize)
    {
        if (Child is { } child)
        {
            child.RenderTransform = _transform;
            _transform.ScaleX = Factor;
            _transform.ScaleY = Factor;
            child.Arrange(new Rect(0, 0, finalSize.Width / Factor, finalSize.Height / Factor));
        }

        return finalSize;
    }

    private UIElement? Child => Children.Count > 0 ? Children[0] : null;

    private double Divide(double length) => double.IsInfinity(length) ? length : length / Factor;

    private void Rasterise()
    {
        if (Child is { } child && XamlRoot is { } root)
        {
            child.RasterizationScale = root.RasterizationScale * Factor;
        }
    }
}
