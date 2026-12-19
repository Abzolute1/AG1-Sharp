using Microsoft.UI.Xaml.Automation.Peers;
using Microsoft.UI.Xaml.Controls;

namespace Ag1.Desktop.Views;

/// <summary>The image itself is a keyboard-accessible painting surface and has a name and instructions.</summary>
internal sealed class ImageBrushCanvas : Grid
{
    protected override AutomationPeer OnCreateAutomationPeer() => new FrameworkElementAutomationPeer(this);
}
