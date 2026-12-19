using Microsoft.UI.Xaml.Automation.Peers;
using Microsoft.UI.Xaml.Controls;

namespace Ag1.Desktop.Views;

/// <summary>
/// A permanent peer for each composer's image slot. WinUI can keep the editor's old automation parent
/// when a draft moves into a new chat. Isolate its subtree so the message field and toolbar remain siblings
/// of this fixed panel in both the start screen and the conversation.
/// </summary>
internal sealed class ImageDraftPanel : Grid
{
    protected override AutomationPeer OnCreateAutomationPeer() => new FrameworkElementAutomationPeer(this);
}
