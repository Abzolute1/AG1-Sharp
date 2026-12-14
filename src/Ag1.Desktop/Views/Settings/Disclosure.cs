using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Automation.Peers;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Shapes;

namespace Ag1.Desktop.Views.Settings;

/// <summary>
/// A quiet disclosure of Settings ("How this is counted"): a text button with a small chevron that points down when open, and the
/// words it holds opened in place under it, fading in through <see cref="Motion"/> (at once when Windows' animations are off). Closed at
/// first. The chevron, a right-pointing one, turns a quarter down over 167 ms through <see cref="Motion"/>.
/// </summary>
internal sealed class Disclosure : StackPanel
{
    private readonly Button _toggle = new() { Style = SettingsParts.Style("Ag1SettingsQuiet"), Margin = new Thickness(-SettingsParts.QuietInset, 4, 0, 0), HorizontalAlignment = HorizontalAlignment.Left };
    private readonly Polyline _chevron = new() { Points = [new(4.5, 3), new(7.5, 6), new(4.5, 9)], Width = 12, Height = 12, Stroke = SettingsParts.Brush("Ag1SubtleForegroundBrush"), StrokeThickness = 1.2, VerticalAlignment = VerticalAlignment.Center };
    private readonly StackPanel _body = new() { Spacing = 4, Padding = new Thickness(0, 4, 0, 0) };
    private readonly string _label;

    public Disclosure(string label, IEnumerable<string> lines, string automationId, bool open, Action<bool> changed)
    {
        ArgumentNullException.ThrowIfNull(lines);
        ArgumentNullException.ThrowIfNull(changed);
        _label = label;
        var words = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 4 };
        words.Children.Add(_chevron);
        words.Children.Add(new TextBlock { Text = label, Style = SettingsParts.Style("Ag1TextHelp"), Foreground = SettingsParts.Brush("Ag1MutedForegroundBrush"), VerticalAlignment = VerticalAlignment.Center });
        _toggle.Content = words;
        AutomationProperties.SetAutomationId(_toggle, automationId);
        foreach (string line in lines)
        {
            _body.Children.Add(new TextBlock { Text = line, Style = SettingsParts.Style("Ag1TextHelp"), TextWrapping = TextWrapping.Wrap });
        }

        AutomationProperties.SetAutomationId(_body, automationId + ".words");
        Children.Add(_toggle);
        Children.Add(_body);
        IsOpen = open;
        Show(animate: false);
        _toggle.Click += (_, _) =>
        {
            IsOpen = !IsOpen;
            Show(animate: true);
            changed(IsOpen);
        };
    }

    /// <summary>Whether the words show.</summary>
    public bool IsOpen { get; private set; }

    private void Show(bool animate)
    {
        _body.Visibility = IsOpen ? Visibility.Visible : Visibility.Collapsed;
        Motion.Rotate(_chevron, IsOpen ? 90 : 0, new System.Numerics.Vector2(6, 6));
        AutomationProperties.SetName(_toggle, _label + (IsOpen ? ", open" : ", closed"));
        if (FrameworkElementAutomationPeer.FromElement(_toggle) is { } peer)
        {
            peer.RaiseAutomationEvent(AutomationEvents.PropertyChanged);
        }

        if (IsOpen && animate)
        {
            Motion.FadeIn(_body);
        }
    }
}
