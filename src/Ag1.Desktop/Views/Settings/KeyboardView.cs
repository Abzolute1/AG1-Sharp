using Ag1.Desktop.Presentation.Shell;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;

namespace Ag1.Desktop.Views.Settings;

/// <summary>
/// Keyboard: every shortcut of the window in one framed list, what it does at the left and its keys in small caps at the right; then
/// the approval sheet's own keys, Alt+A to approve among them (built, waiting for the owner's word).
/// </summary>
internal sealed class KeyboardView : UserControl, ISettingsTopicView
{
    public KeyboardView()
    {
        var page = new StackPanel();
        page.Children.Add(SettingsParts.Lead("Every shortcut of the window, and the approval sheet's own. Settings closes with Escape."));
        page.Children.Add(SettingsParts.Heading("The window", first: true));
        Border window = SettingsParts.Frame(Shortcuts.Listed.Select(static shortcut => (UIElement)SettingsParts.Row(shortcut.Description, SettingsParts.Keys(shortcut.Keys), ShellBinds.ShortcutName(shortcut.Description, shortcut.Spoken))));
        AutomationProperties.SetAutomationId(window, "settings.keyboard");
        AutomationProperties.SetName(window, "Keyboard shortcuts");
        page.Children.Add(window);
        page.Children.Add(SettingsParts.Heading("Writing a message"));
        page.Children.Add(SettingsParts.Frame(
        [
            SettingsParts.Row("Use Windows voice typing in the message box", SettingsParts.Keys("Win H"), "Windows voice typing, Windows key and H"),
        ]));
        page.Children.Add(SettingsParts.Lead("Windows uses online speech recognition for voice typing. Review the text, then press Enter to send."));
        page.Children.Add(SettingsParts.Heading("The approval sheet"));
        page.Children.Add(SettingsParts.Frame(
        [
            SettingsParts.Row("Deny the request", SettingsParts.Keys("Esc"), "Deny the request: Escape"),
            SettingsParts.Row("Approve, once all of the request was shown. Enter never approves.", SettingsParts.Keys("Alt A"), "Approve, once all of the request was shown: Alt A. Enter never approves."),
        ]));
        Content = page;
    }

    public FrameworkElement View => this;

    public UIElement? TitleActions => null;

    public bool NeedsHost => false;

    public void Attach(ShellContext context)
    {
    }

    public Task ShowAsync(string page) => Task.CompletedTask;

    public void Left()
    {
    }
}
