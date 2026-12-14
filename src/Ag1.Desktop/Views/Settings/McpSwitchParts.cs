using Ag1.Desktop.Presentation.Pages;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;

namespace Ag1.Desktop.Views.Settings;

/// <summary>
/// What an opened server row adds from the directory's methods (2026-12-03): "Turn off" without removing it, or "Turn on" again
/// (<c>mcp.switch</c>), and "Update to 1.2.0" when the directory lists a newer version (<c>mcp.catalog.update</c>, asked first).
/// </summary>
internal static class McpSwitchParts
{
    /// <summary>Adds the row's switch, and its update when there is one, to <paramref name="actions"/>.</summary>
    public static void Add(Panel actions, McpServerRow row, McpCatalogViewModel catalog)
    {
        ArgumentNullException.ThrowIfNull(actions);
        ArgumentNullException.ThrowIfNull(row);
        ArgumentNullException.ThrowIfNull(catalog);
        bool off = row.Body.Off;
        var turn = new Button { Style = SettingsParts.Style("Ag1SettingsButton"), Content = off ? "Turn on" : "Turn off" };
        AutomationProperties.SetAutomationId(turn, row.AutomationId + ".switch");
        AutomationProperties.SetName(turn, off ? "Turn " + row.Name + " on again" : "Turn " + row.Name + " off without removing it");
        turn.Click += (_, _) => Faults.Run(() => catalog.SwitchAsync(row.Name, off, CancellationToken.None));
        actions.Children.Add(turn);
        if (row.Body.UpdateVersion is { } version)
        {
            var update = new Button { Style = SettingsParts.Style("Ag1SettingsButton"), Content = "Update to " + version };
            AutomationProperties.SetAutomationId(update, row.AutomationId + ".update");
            AutomationProperties.SetName(update, "Update " + row.Name + " to version " + version + "; AG1 Sharp asks you first");
            update.Click += (_, _) => Faults.Run(() => catalog.UpdateAsync(row.Name, CancellationToken.None));
            actions.Children.Add(update);
        }
    }
}
