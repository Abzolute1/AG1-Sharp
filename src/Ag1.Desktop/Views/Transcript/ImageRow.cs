using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Windows.Foundation;

namespace Ag1.Desktop.Views.Transcript;

/// <summary>
/// The images of a message (images of 2026-12-04): fixed boxes laid in lines against the right edge, as the bubble is, wrapping onto
/// another line when the column is narrow. Each box's size is known before its pixels come, so the row's height is the same before and
/// after they arrive.
/// </summary>
internal sealed class ImageRow : Panel
{
    private const double Gap = 8;

    protected override Size MeasureOverride(Size availableSize)
    {
        double width = double.IsInfinity(availableSize.Width) ? double.MaxValue : availableSize.Width;
        double used = 0, lineWidth = 0, lineHeight = 0, height = 0;
        foreach (UIElement child in Children)
        {
            child.Measure(new Size(width, double.PositiveInfinity));
            Size size = child.DesiredSize;
            if (lineWidth > 0 && lineWidth + Gap + size.Width > width)
            {
                height += lineHeight + Gap;
                used = Math.Max(used, lineWidth);
                lineWidth = 0;
                lineHeight = 0;
            }

            lineWidth += (lineWidth > 0 ? Gap : 0) + size.Width;
            lineHeight = Math.Max(lineHeight, size.Height);
        }

        used = Math.Max(used, lineWidth);
        return new Size(Math.Min(used, width), height + lineHeight);
    }

    protected override Size ArrangeOverride(Size finalSize)
    {
        var line = new List<UIElement>();
        double lineWidth = 0, lineHeight = 0, top = 0;
        foreach (UIElement child in Children)
        {
            Size size = child.DesiredSize;
            if (line.Count > 0 && lineWidth + Gap + size.Width > finalSize.Width)
            {
                Place(line, lineWidth, top, finalSize.Width);
                top += lineHeight + Gap;
                line.Clear();
                lineWidth = 0;
                lineHeight = 0;
            }

            lineWidth += (line.Count > 0 ? Gap : 0) + size.Width;
            lineHeight = Math.Max(lineHeight, size.Height);
            line.Add(child);
        }

        Place(line, lineWidth, top, finalSize.Width);
        return finalSize;
    }

    /// <summary>Places one line of boxes against the right edge.</summary>
    private static void Place(List<UIElement> line, double lineWidth, double top, double width)
    {
        double left = Math.Max(0, width - lineWidth);
        foreach (UIElement child in line)
        {
            child.Arrange(new Rect(left, top, child.DesiredSize.Width, child.DesiredSize.Height));
            left += child.DesiredSize.Width + Gap;
        }
    }
}
