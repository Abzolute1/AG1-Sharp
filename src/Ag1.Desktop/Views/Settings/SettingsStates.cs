using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;

namespace Ag1.Desktop.Views.Settings;

/// <summary>
/// The designed states every Host-backed page of Settings shows in place of its content, all in the Graphite language and in the same
/// content column, never a bare sentence: reading (a small quiet ring beside one line); and one shape for empty, failed and offline,
/// a 16 px outline icon in the quiet colour, a short heading in the primary colour, one line in the muted colour, and the one action
/// that helps. Each stands in a group's soft panel, as the rows it replaces would (the v13 boards).
/// </summary>
internal static class SettingsStates
{
    /// <summary>The outline of the failed state: a circle with an exclamation.</summary>
    public const string ProblemIcon = SettingsParts.ProblemMarkData;

    /// <summary>The outline of the offline state: a plug with its cord cut.</summary>
    public const string OfflineIcon = "M5.5,2 V5 M10.5,2 V5 M4,5 H12 V8 A4,4 0 0 1 4,8 Z M8,12 V14.5 M2,2 L14,14";

    /// <summary>The outline of an empty list: a tray.</summary>
    public const string EmptyIcon = "M2.5,9 L4.5,3.5 H11.5 L13.5,9 V12.5 H2.5 Z M2.5,9 H6 A2,2 0 0 0 10,9 H13.5";

    /// <summary>Reading for the first time.</summary>
    public static StackPanel Loading(string words)
    {
        var state = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 12, Padding = new Thickness(16, 16, 16, 16), Background = SettingsParts.Brush("Ag1PanelBrush"), CornerRadius = new CornerRadius(10) };
        state.Children.Add(new ProgressRing { Width = 16, Height = 16, IsActive = true, VerticalAlignment = VerticalAlignment.Center });
        state.Children.Add(new TextBlock { Text = words, Style = SettingsParts.Style("Ag1SettingsLine"), VerticalAlignment = VerticalAlignment.Center });
        AutomationProperties.SetName(state, words);
        AutomationProperties.SetLiveSetting(state, Microsoft.UI.Xaml.Automation.Peers.AutomationLiveSetting.Polite);
        return state;
    }

    /// <summary>Nothing here yet: the area's icon, its name, what to do, and the action that helps when there is one.</summary>
    public static StackPanel Empty(string name, string words, string automationId, string icon = EmptyIcon, string? action = null, Action? act = null) =>
        Message(icon, name, words, automationId, action, act);

    /// <summary>It could not be read: a plain heading, why in plain words, and Try again.</summary>
    public static StackPanel Failed(string problem, Action retry, string heading = "This could not be read")
    {
        ArgumentNullException.ThrowIfNull(retry);
        StackPanel state = Message(ProblemIcon, heading, problem, "settings.failed", "Try again", retry, "settings.retry");
        if (state.Children[2] is TextBlock words)
        {
            AutomationProperties.SetAutomationId(words, "settings.problem");
            AutomationProperties.SetLiveSetting(words, Microsoft.UI.Xaml.Automation.Peers.AutomationLiveSetting.Assertive);
        }

        return state;
    }

    /// <summary>
    /// The one shape of a state: a 16 px outline icon in the quiet colour, 12 px down a heading in the primary colour (14/20 medium), 4 px
    /// down one line in the muted colour, and 16 px down the action, a secondary button, when there is one.
    /// </summary>
    public static StackPanel Message(string icon, string heading, string line, string automationId, string? action = null, Action? act = null, string? actionId = null)
    {
        var state = new StackPanel { Padding = new Thickness(16, 16, 16, 16), Background = SettingsParts.Brush("Ag1PanelBrush"), CornerRadius = new CornerRadius(10), HorizontalAlignment = HorizontalAlignment.Stretch };
        Microsoft.UI.Xaml.Shapes.Path mark = SettingsNav.Icon(icon, 16);
        mark.HorizontalAlignment = HorizontalAlignment.Left;
        mark.Margin = new Thickness(0, 0, 0, 12);
        state.Children.Add(mark);
        state.Children.Add(new TextBlock { Text = heading, Style = SettingsParts.Style("Ag1SettingsName"), TextWrapping = TextWrapping.Wrap });
        state.Children.Add(new TextBlock { Text = line, Style = SettingsParts.Style("Ag1SettingsLine"), TextWrapping = TextWrapping.Wrap });
        if (action is not null && act is not null)
        {
            var button = new Button { Content = action, Style = SettingsParts.Style("Ag1SettingsButton"), Margin = new Thickness(0, 16, 0, 0) };
            AutomationProperties.SetAutomationId(button, actionId ?? automationId + ".action");
            button.Click += (_, _) => act();
            state.Children.Add(button);
        }

        AutomationProperties.SetAutomationId(state, automationId);
        AutomationProperties.SetName(state, heading + ". " + line);
        return state;
    }
}
