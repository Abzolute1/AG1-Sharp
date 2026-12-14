using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Windows.Foundation;

namespace Ag1.Desktop.Views.Transcript;

/// <summary>
/// The buttons of a decision card (2026-12-10): laid in lines from the left with the app's 8 px gap, the first first, wrapping onto another
/// line when the column is narrow. A button wider than the column is given the column's width, so that its words wrap inside it and are
/// never cut.
/// </summary>
internal sealed class ChoiceRow : Panel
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
        double left = 0, top = 0, lineHeight = 0;
        foreach (UIElement child in Children)
        {
            Size size = child.DesiredSize;
            if (left > 0 && left + size.Width > finalSize.Width)
            {
                top += lineHeight + Gap;
                left = 0;
                lineHeight = 0;
            }

            child.Arrange(new Rect(left, top, Math.Min(size.Width, finalSize.Width), size.Height));
            left += size.Width + Gap;
            lineHeight = Math.Max(lineHeight, size.Height);
        }

        return finalSize;
    }
}
