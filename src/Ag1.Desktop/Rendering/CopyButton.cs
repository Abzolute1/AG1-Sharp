using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;

namespace Ag1.Desktop.Rendering;

/// <summary>
/// A quiet button that copies a text and says so (C15, C16): "Copy" becomes "Copied", and its accessible name follows,
/// so a screen reader hears that the copy happened. A clipboard another app holds leaves the button as it was.
/// </summary>
internal static class CopyButton
{
    public static Button Build(string text, string id, string name)
    {
        var button = new Button
        {
            Style = (Style)Application.Current.Resources["Ag1CompactButton"],
            Content = "Copy",
            HorizontalAlignment = HorizontalAlignment.Right,
            VerticalAlignment = VerticalAlignment.Center,
        };
        AutomationProperties.SetAutomationId(button, id);
        AutomationProperties.SetName(button, name);
        button.Click += (_, _) => Copy(text, button, name);
        return button;
    }

    /// <summary>Puts <paramref name="text"/> on the clipboard and shows that it was copied.</summary>
    public static void Copy(string text, Button button, string name)
    {
        ArgumentNullException.ThrowIfNull(button);
        if (!Faults.Copy(text ?? string.Empty))
        {
            return;
        }

        button.Content = "Copied";
        AutomationProperties.SetName(button, name.Replace("Copy", "Copied", StringComparison.Ordinal));
    }
}
