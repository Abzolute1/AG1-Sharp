using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation.Peers;
using Microsoft.UI.Xaml.Controls;

namespace Ag1.Desktop.Views;

/// <summary>Replaces the text-model tools while keeping the chat's own input and tab order.</summary>
internal sealed partial class ImageBar : UserControl
{
    public ImageBar()
    {
        InitializeComponent();
        SizeChanged += (_, size) => ModeText.Visibility = size.NewSize.Width < 340 ? Visibility.Collapsed : Visibility.Visible;
    }

    protected override AutomationPeer OnCreateAutomationPeer() => new FrameworkElementAutomationPeer(this);
}
