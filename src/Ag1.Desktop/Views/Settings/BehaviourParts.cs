using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;

namespace Ag1.Desktop.Views.Settings;

/// <summary>
/// The pieces the Host-backed pages build in code beside <see cref="SettingsParts"/>: a row of a panel (a name, one muted line, its
/// control at the right), a choice row of a panel, and a quiet text link.
/// </summary>
internal static class BehaviourParts
{
    /// <summary>A row of a panel: <paramref name="name"/> and <paramref name="line"/> at the left, <paramref name="control"/> at the right.</summary>
    public static Grid FormRow(string name, TextBlock line, FrameworkElement? control)
    {
        ArgumentNullException.ThrowIfNull(line);
        return SettingsParts.Setting(name, line, control);
    }

    /// <summary>
    /// A choice as a row: its name (with <paramref name="quiet"/>, such as "Default", after it in the quiet colour) and one muted line;
    /// the selected fill and a check at the right when it holds.
    /// </summary>
    public static RadioButton ChoiceRow(string name, string line, string group, string automationId, string accessibleName, string quiet = "")
    {
        var words = new StackPanel();
        var title = new TextBlock { Style = SettingsParts.Style("Ag1SettingsName") };
        title.Inlines.Add(new Microsoft.UI.Xaml.Documents.Run { Text = name });
        if (quiet.Length > 0)
        {
            title.Inlines.Add(new Microsoft.UI.Xaml.Documents.Run { Text = "  " + quiet, FontFamily = (Microsoft.UI.Xaml.Media.FontFamily)Application.Current.Resources["Ag1InterfaceFont"], FontWeight = Microsoft.UI.Text.FontWeights.Normal, Foreground = SettingsParts.Brush("Ag1SubtleForegroundBrush") });
        }

        words.Children.Add(title);
        if (line.Length > 0)
        {
            words.Children.Add(new TextBlock { Text = line, Style = SettingsParts.Style("Ag1SettingsLine"), TextWrapping = TextWrapping.Wrap });
        }

        var choice = new RadioButton { Style = SettingsParts.Style("Ag1ChoiceRow"), Content = words, GroupName = group, CornerRadius = new CornerRadius(0), Tag = SettingsParts.SettingMark + name };
        AutomationProperties.SetAutomationId(choice, automationId);
        AutomationProperties.SetName(choice, accessibleName);
        return choice;
    }

    /// <summary>A quiet text button that leads elsewhere: "Change in Folders and tools", its words in line with the text above.</summary>
    public static Button Link(string words, string automationId, Action go)
    {
        ArgumentNullException.ThrowIfNull(go);
        var link = new Button { Style = SettingsParts.Style("Ag1SettingsQuiet"), Content = words, Margin = new Thickness(0, 8, 0, 0) };
        AutomationProperties.SetAutomationId(link, automationId);
        link.Click += (_, _) => go();
        return link;
    }

    /// <summary>A small help line at the foot of a group, 8 px in.</summary>
    public static TextBlock Help(string words, double top = 8) => new() { Text = words, Style = SettingsParts.Style("Ag1SettingsHelp"), Margin = new Thickness(8, top, 8, 0), TextWrapping = TextWrapping.Wrap };
}
