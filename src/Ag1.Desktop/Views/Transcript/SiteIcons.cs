using System.Runtime.InteropServices.WindowsRuntime;
using Ag1.Desktop.Presentation.Conversation;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Automation.Peers;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Imaging;

namespace Ag1.Desktop.Views.Transcript;

/// <summary>
/// Sites' icons as round marks (plan revision 76, design notes C21): a 20 px circle on the card colour
/// with a 1 px border, the icon 16 px in its centre, or the site's first letter when it has none. In a stack each overlaps
/// the one before it, with a ring in the background colour between them. They fade in, unless animations are off, as <c>Motion</c> fades (C43).
/// The pixels are the Host's, already decoded: nothing here decodes an image from the network.
/// </summary>
internal static class SiteIcons
{
    /// <summary>The most icons a stack shows.</summary>
    public const int MaxInStack = 3;

    private const double Side = 20;
    private const double Overlap = 6;

    /// <summary>A stack of the first sources' icons, one per site.</summary>
    public static FrameworkElement Stack(IReadOnlyList<SourceItem> sources)
    {
        var stack = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
        AutomationProperties.SetAccessibilityView(stack, AccessibilityView.Raw);
        int index = 0;
        foreach (SourceItem source in (sources ?? []).DistinctBy(static source => source.ShownHost, StringComparer.OrdinalIgnoreCase).Take(MaxInStack))
        {
            FrameworkElement icon = Round(source, ringed: true);
            icon.Margin = new Thickness(index == 0 ? 0 : -Overlap, 0, 0, 0);
            Canvas.SetZIndex(icon, MaxInStack - index);
            stack.Children.Add(icon);
            index++;
        }

        FadeIn(stack);
        return stack;
    }

    /// <summary>
    /// A web step's sites on its line (2026-12-03): the first <see cref="WorkRow.MarksShown"/> as overlapping round marks, each its
    /// site's icon once it arrived and its letter until then, in a circle of the same size so that nothing moves when the icon comes;
    /// a site being contacted drawn a little quieter, one that failed quieter still; then <c>+N</c> for the rest. Fills
    /// <paramref name="into"/>, which keeps its place on the line.
    /// </summary>
    public static void Marks(StackPanel into, IReadOnlyList<SiteMark> marks, string more)
    {
        ArgumentNullException.ThrowIfNull(into);
        into.Children.Clear();
        int index = 0;
        foreach (SiteMark mark in (marks ?? []).Take(WorkRow.MarksShown))
        {
            FrameworkElement icon = Round(mark.Site, ringed: true);
            icon.Margin = new Thickness(index == 0 ? 0 : -Overlap, 0, 0, 0);
            icon.Opacity = mark.Failed ? 0.4 : mark.Busy ? 0.7 : 1;
            Canvas.SetZIndex(icon, WorkRow.MarksShown - index);
            ToolTipService.SetToolTip(icon, mark.Site.ShownHost);
            into.Children.Add(icon);
            index++;
        }

        if (more.Length > 0)
        {
            TextBlock rest = Ui.Text("Ag1TextMeta", more);
            rest.Margin = new Thickness(4, 0, 0, 0);
            rest.VerticalAlignment = VerticalAlignment.Center;
            into.Children.Add(rest);
        }

        into.Visibility = into.Children.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
    }

    /// <summary>One site's icon in its circle; <paramref name="ringed"/> adds the ring a stack needs between icons.</summary>
    public static FrameworkElement Round(SourceItem source, bool ringed)
    {
        ArgumentNullException.ThrowIfNull(source);
        var circle = new Border
        {
            Width = Side,
            Height = Side,
            CornerRadius = new CornerRadius(Side / 2),
            Background = Ui.Brush(source.HasIcon ? "Ag1CardBrush" : "Ag1MutedBrush"),
            BorderBrush = Ui.Brush("Ag1BorderBrush"),
            BorderThickness = new Thickness(1),
            Child = source.HasIcon ? Image(source) : Letter(source),
        };
        ToolTipService.SetToolTip(circle, source.ShownHost);
        if (!ringed)
        {
            return circle;
        }

        return new Border
        {
            CornerRadius = new CornerRadius((Side / 2) + 2),
            BorderBrush = Ui.Brush("Ag1BackgroundBrush"),
            BorderThickness = new Thickness(2),
            Child = circle,
        };
    }

    private static Image Image(SourceItem source)
    {
        var bitmap = new WriteableBitmap(SourceItem.IconSize, SourceItem.IconSize);
        using (Stream pixels = bitmap.PixelBuffer.AsStream())
        {
            pixels.Write(source.Pixels.Span);
        }

        bitmap.Invalidate();
        return new Image
        {
            Source = bitmap,
            Width = 16,
            Height = 16,
            Stretch = Stretch.Uniform,
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center,
        };
    }

    private static TextBlock Letter(SourceItem source) => new()
    {
        Text = source.Initial,
        FontSize = 11,
        FontWeight = Microsoft.UI.Text.FontWeights.SemiBold,
        FontFamily = (FontFamily)Application.Current.Resources["Ag1InterfaceFontSemiBold"],
        Foreground = Ui.Brush("Ag1MutedForegroundBrush"),
        HorizontalAlignment = HorizontalAlignment.Center,
        VerticalAlignment = VerticalAlignment.Center,
    };

    /// <summary>Fades an element in once it is shown, unless animations are off: through <see cref="Motion"/>, the only place one starts (C43).</summary>
    private static void FadeIn(FrameworkElement element) => Motion.FadeInWhenShown(element);
}
