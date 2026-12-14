using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.UI.Xaml.Documents;
using Windows.Foundation;

namespace Ag1.Desktop.Views.Transcript;

/// <summary>
/// What a link in the model's text does when it is clicked (v11 stage B): never navigate. A small flyout says where it goes, its
/// whole host and path, with Open, for a web or mail address only, and Copy. The text is the model's, so its words are never
/// trusted to say where a link leads; the flyout says it from the address itself.
/// </summary>
internal static class LinkFlyout
{
    /// <summary>Where <paramref name="target"/> goes, in a few words: its host and path, or the address as written.</summary>
    public static string Where(string target) =>
        Uri.TryCreate(target, UriKind.Absolute, out Uri? address) && address.Host.Length > 0
            ? address.Host + (address.PathAndQuery.Length > 1 ? address.PathAndQuery : string.Empty)
            : target;

    /// <summary>Whether the app offers to open <paramref name="target"/>: web and mail addresses only.</summary>
    public static bool CanOpen(string target) =>
        Uri.TryCreate(target, UriKind.Absolute, out Uri? address) && address.Scheme is "https" or "http" or "mailto";

    /// <summary>Opens the flyout for <paramref name="link"/>, under it in <paramref name="owner"/>.</summary>
    public static void Show(Hyperlink link, FrameworkElement owner, string target)
    {
        var flyout = new Flyout { Placement = FlyoutPlacementMode.BottomEdgeAlignedLeft };
        flyout.Content = Content(target, flyout);
        Rect at = link.ContentStart.GetCharacterRect(Microsoft.UI.Xaml.Documents.LogicalDirection.Forward);
        flyout.ShowAt(owner, new FlyoutShowOptions { Position = new Point(at.X, at.Y + at.Height + 4) });
    }

    /// <summary>Opens the flyout for <paramref name="target"/> under <paramref name="anchor"/>, such as a web call's source.</summary>
    public static void Show(FrameworkElement anchor, string target)
    {
        var flyout = new Flyout { Placement = FlyoutPlacementMode.BottomEdgeAlignedLeft };
        flyout.Content = Content(target, flyout);
        flyout.ShowAt(anchor);
    }

    private static StackPanel Content(string target, Flyout flyout)
    {
        bool web = Uri.TryCreate(target, UriKind.Absolute, out Uri? address) && address.Host.Length > 0;
        var panel = new StackPanel { Spacing = 8, MaxWidth = 360 };
        panel.Children.Add(Ui.Text("Ag1TextUiMedium", web ? address!.Host : "Link"));
        TextBlock full = Ui.Text("Ag1TextCodeSmall", web ? Where(target) : target, "Ag1MutedForegroundBrush");
        full.TextWrapping = TextWrapping.WrapWholeWords;
        full.IsTextSelectionEnabled = true;
        AutomationProperties.SetName(full, "Goes to " + target);
        AutomationProperties.SetAutomationId(full, "conversation.link.address");
        panel.Children.Add(full);

        var actions = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 4 };
        Button open = Action("Open", "conversation.link.open", "Open " + Where(target) + " in the browser");
        open.IsEnabled = CanOpen(target);
        open.Click += (_, _) =>
        {
            flyout.Hide();
            if (Uri.TryCreate(target, UriKind.Absolute, out Uri? page))
            {
                Faults.Run(() => Faults.OpenAsync(page));
            }
        };
        Button copy = Action("Copy", "conversation.link.copy", "Copy the address");
        copy.Click += (_, _) =>
        {
            if (Faults.Copy(target))
            {
                copy.Content = "Copied";
                AutomationProperties.SetName(copy, "Copied the address");
            }
        };
        actions.Children.Add(open);
        actions.Children.Add(copy);
        panel.Children.Add(actions);
        return panel;
    }

    private static Button Action(string words, string id, string name)
    {
        var button = new Button { Style = Ui.Style("Ag1Button"), Content = words, MinHeight = 28 };
        AutomationProperties.SetAutomationId(button, id);
        AutomationProperties.SetName(button, name);
        return button;
    }
}
