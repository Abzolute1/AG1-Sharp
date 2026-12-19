using Microsoft.UI.Xaml.Automation.Peers;
using Microsoft.UI.Xaml.Controls;

namespace Ag1.Desktop.Views;

/// <summary>File actions for a selected picture. The chat toolbar always stays in place.</summary>
internal sealed partial class ImageBar : UserControl
{
    public ImageBar() => InitializeComponent();

    protected override AutomationPeer OnCreateAutomationPeer() => new FrameworkElementAutomationPeer(this);
}
