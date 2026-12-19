using Ag1.Desktop.Presentation.Shell;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Automation.Peers;
using Microsoft.UI.Xaml.Controls;

namespace Ag1.Desktop.Views.Settings;

/// <summary>Control for an installed engine. It stays in Local models and uses the standard settings row.</summary>
internal static class QwenImageSection
{
    public static Grid Row(ImageServerControl engine, TextBox port, TextBlock detail, string manual)
    {
        const string Name = "Qwen Image 2.1 Turbo";
        var status = new TextBlock();
        var button = new Button { Style = SettingsParts.Style("Ag1SettingsButton") };
        AutomationProperties.SetAutomationId(button, "settings.images.qwen");
        AutomationProperties.SetAutomationId(status, "settings.images.qwen.status");
        AutomationProperties.SetLiveSetting(status, AutomationLiveSetting.Polite);

        void Refresh()
        {
            status.Text = engine.Description;
            string action = engine.Action;
            button.Content = action;
            AutomationProperties.SetName(button, action + " " + Name);
            port.IsEnabled = !engine.Active;
            detail.Text = engine.Active ? "Your saved port is for an external server. Qwen Image manages its own connection." : manual;
        }

        void Changed(object? sender, EventArgs args) => Refresh();

        Grid row = SettingsParts.Setting(Name, status, button);
        row.Loaded += (_, _) =>
        {
            engine.Changed -= Changed;
            engine.Changed += Changed;
            Refresh();
        };
        row.Unloaded += (_, _) => engine.Changed -= Changed;
        button.Click += (_, _) => Faults.Run(engine.ToggleAsync);
        Refresh();
        return row;
    }
}
