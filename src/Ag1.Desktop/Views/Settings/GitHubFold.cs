using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Automation.Peers;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Shapes;

namespace Ag1.Desktop.Views.Settings;

/// <summary>
/// A quiet fold of Settings → GitHub, drawn as <see cref="Disclosure"/> draws one (a text button with a small chevron that turns down when
/// open), whose content is built only when it is first opened and built again when what it shows changed while open: a page of 500
/// repositories builds none of their settings until one is opened.
/// </summary>
internal sealed class GitHubFold : StackPanel
{
    private readonly Button _toggle = new() { Style = SettingsParts.Style("Ag1SettingsQuiet"), Margin = new Thickness(-SettingsParts.QuietInset, 0, 0, 0), HorizontalAlignment = HorizontalAlignment.Left };
    private readonly Polyline _chevron = new() { Points = [new(4.5, 3), new(7.5, 6), new(4.5, 9)], Width = 12, Height = 12, Stroke = SettingsParts.Brush("Ag1SubtleForegroundBrush"), StrokeThickness = 1.2, VerticalAlignment = VerticalAlignment.Center };
    private readonly ContentPresenter _body = new();
    private readonly Func<UIElement> _build;
    private readonly string _label;
    private bool _stale = true;

    public GitHubFold(string label, string automationId, Func<UIElement> build, bool open = false)
    {
        ArgumentNullException.ThrowIfNull(build);
        _label = label;
        _build = build;
        var words = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 4 };
        words.Children.Add(_chevron);
        words.Children.Add(new TextBlock { Text = label, Style = SettingsParts.Style("Ag1TextHelp"), Foreground = SettingsParts.Brush("Ag1MutedForegroundBrush"), VerticalAlignment = VerticalAlignment.Center });
        _toggle.Content = words;
        AutomationProperties.SetAutomationId(_toggle, automationId);
        AutomationProperties.SetAutomationId(_body, automationId + ".body");
        Children.Add(_toggle);
        Children.Add(_body);
        _toggle.Click += (_, _) =>
        {
            IsOpen = !IsOpen;
            Show(animate: true);
        };
        IsOpen = open;
        Show(animate: false);
    }

    /// <summary>Whether the content shows.</summary>
    public bool IsOpen { get; private set; }

    /// <summary>What the content shows changed: built again now when open, else when next opened.</summary>
    public void Refresh()
    {
        _stale = true;
        if (IsOpen)
        {
            Show(animate: false);
        }
        else
        {
            _body.Content = null;
        }
    }

    private void Show(bool animate)
    {
        if (IsOpen && _stale)
        {
            _body.Content = _build();
            _stale = false;
        }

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
