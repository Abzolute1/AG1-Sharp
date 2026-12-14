using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation.Peers;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Shapes;

namespace Ag1.Desktop.Approvals;

/// <summary>
/// The approval sheet's "Details" (v11, stage D): a quiet button with a chevron that opens and closes a part of the sheet elsewhere,
/// and tells UI Automation it expands and collapses, as the Expander before it did.
/// </summary>
internal sealed class DisclosureButton : Button
{
    private readonly Polyline _chevron;

    public DisclosureButton(string text)
        : this(new TextBlock { Text = text, Style = (Style)Application.Current.Resources["Ag1TextUi"], Foreground = (Brush)Application.Current.Resources["Ag1MutedForegroundBrush"], VerticalAlignment = VerticalAlignment.Center })
    {
    }

    /// <summary>A chevron and then <paramref name="parts"/>, each centred in one row: the small approval card's line (2026-12-13).</summary>
    public DisclosureButton(params UIElement[] parts)
    {
        ArgumentNullException.ThrowIfNull(parts);
        Style = (Style)Application.Current.Resources["Ag1ChipButton"];
        _chevron = new Polyline
        {
            Width = 10,
            Height = 10,
            Stroke = (Brush)Application.Current.Resources["Ag1MutedForegroundBrush"],
            StrokeThickness = 1.3,
            VerticalAlignment = VerticalAlignment.Center,
            RenderTransformOrigin = new Windows.Foundation.Point(0.5, 0.5),
            RenderTransform = new RotateTransform(),
        };
        foreach ((double x, double y) in new[] { (3.75, 2.5), (6.25, 5.0), (3.75, 7.5) })
        {
            _chevron.Points.Add(new Windows.Foundation.Point(x, y));
        }

        // A grid, not a stack, so that the last part is given the width left and a long line ends within the button.
        var content = new Grid { ColumnSpacing = 6 };
        UIElement[] all = [_chevron, .. parts];
        for (int at = 0; at < all.Length; at++)
        {
            content.ColumnDefinitions.Add(new ColumnDefinition { Width = at == all.Length - 1 ? new GridLength(1, GridUnitType.Star) : GridLength.Auto });
            Grid.SetColumn((FrameworkElement)all[at], at);
            content.Children.Add(all[at]);
        }

        Content = content;
        Click += (_, _) => IsExpanded = !IsExpanded;
    }

    /// <summary>Whether the part it opens is open.</summary>
    public bool IsExpanded
    {
        get;
        set
        {
            if (field == value)
            {
                return;
            }

            field = value;
            ((RotateTransform)_chevron.RenderTransform).Angle = value ? 90 : 0;
            Toggled?.Invoke(value);
            if (FrameworkElementAutomationPeer.FromElement(this) is DisclosureButtonPeer peer)
            {
                peer.Changed(!value, value);
            }
        }
    }

    /// <summary>It opened or closed.</summary>
    public Action<bool>? Toggled { get; set; }

    protected override AutomationPeer OnCreateAutomationPeer() => new DisclosureButtonPeer(this);
}
