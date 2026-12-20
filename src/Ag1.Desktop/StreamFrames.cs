#if DEBUG
using System.Globalization;
using Ag1.Desktop.Presentation.Conversation;
using Ag1.Desktop.Presentation.Shell;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Automation.Peers;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;

namespace Ag1.Desktop;

/// <summary>
/// A scrolled-away answer has no automation peer when its row is virtualised. Let the streaming test wait for
/// the frame that includes each batch without bringing that row back into view. Only the length leaves the model.
/// </summary>
internal static class StreamFrames
{
    public static void Attach(Panel root, ShellViewModel shell)
    {
        if (!string.Equals(Environment.GetEnvironmentVariable("AG1S_DESKTOP_STREAM_PROBE"), "1", StringComparison.Ordinal))
        {
            return;
        }

        var counter = new TextBlock { Opacity = 0, IsHitTestVisible = false, Width = 1, Height = 1, HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Top };
        AutomationProperties.SetAutomationId(counter, "diagnostics.stream");
        root.Children.Add(counter);
        int previous = -1;
        root.Loaded += (_, _) => CompositionTarget.Rendering += OnFrame;
        root.Unloaded += (_, _) => CompositionTarget.Rendering -= OnFrame;

        void OnFrame(object? _, object __)
        {
            AnswerBlock? live = shell.Conversation?.Transcript.Blocks.OfType<AnswerBlock>()
                .LastOrDefault(static block => string.Equals(block.AutomationPrefix, "conversation.live", StringComparison.Ordinal));
            int length = live?.Document.Length ?? 0;
            if (length != previous)
            {
                string before = previous.ToString(CultureInfo.InvariantCulture);
                string after = length.ToString(CultureInfo.InvariantCulture);
                previous = length;
                AutomationProperties.SetName(counter, after);
                if (AutomationPeer.ListenerExists(AutomationEvents.PropertyChanged) && FrameworkElementAutomationPeer.FromElement(counter) is { } peer)
                {
                    peer.RaisePropertyChangedEvent(AutomationElementIdentifiers.NameProperty, before, after);
                }
            }
        }
    }
}
#endif
