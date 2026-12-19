using Ag1.Desktop.Presentation.Pages;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Documents;

namespace Ag1.Desktop.Views.Settings;

/// <summary>
/// One setting of a local model (LocalModels-v11): its label (13 px medium), its control, and the Host's plain line under it with the
/// suggestion for this PC. A field saves when it is left or Enter is pressed and only when it changed; a choice and a switch save at
/// once. Nothing is held here: the row shows the Host's answer.
/// </summary>
internal sealed class LocalSettingView : StackPanel
{
    public LocalSettingView(LocalSettingRow setting, bool canChange, Func<string, string, Task<bool>> write, Func<Task<bool>> save)
    {
        ArgumentNullException.ThrowIfNull(setting);
        ArgumentNullException.ThrowIfNull(write);
        ArgumentNullException.ThrowIfNull(save);
        MinWidth = 0;
        Children.Add(new TextBlock { Text = setting.Label, Style = SettingsParts.Style("Ag1SettingsSmallLabel") });
        FrameworkElement control = setting.IsChoice
            ? Choice(setting, canChange, write)
            : setting.IsSwitch
                ? Switch(setting, canChange, write)
                : Field(setting, canChange, save);
        control.HorizontalAlignment = HorizontalAlignment.Stretch;
        AutomationProperties.SetAutomationId(control, setting.AutomationId);
        AutomationProperties.SetName(control, setting.Label);
        AutomationProperties.SetHelpText(control, setting.Help);
        Children.Add(control);
        var help = new TextBlock { Text = setting.Help, Style = SettingsParts.Style("Ag1SettingsHelp"), TextWrapping = TextWrapping.Wrap };
        Children.Add(help);
        Loaded += (_, _) =>
        {
            setting.PropertyChanged += Updated;
            Refresh();
        };
        Unloaded += (_, _) => setting.PropertyChanged -= Updated;

        void Updated(object? sender, System.ComponentModel.PropertyChangedEventArgs args)
        {
            if (args.PropertyName is nameof(LocalSettingRow.Text) or "")
            {
                Refresh();
            }
        }

        void Refresh()
        {
            _showing = true;
            if (control is TextBox text && text.FocusState == FocusState.Unfocused && !string.Equals(text.Text, setting.Text, StringComparison.Ordinal))
            {
                text.Text = setting.Text;
            }
            else if (control is ComboBox choice && choice.IsEnabled)
            {
                choice.SelectedItem = setting.Text;
            }
            else if (control is ToggleSwitch toggle && toggle.IsEnabled)
            {
                toggle.IsOn = setting.IsOn;
            }

            _showing = false;
            help.Text = setting.Help;
            AutomationProperties.SetHelpText(control, setting.Help);
        }
    }

    private bool _showing;

    private ComboBox Choice(LocalSettingRow setting, bool canChange, Func<string, string, Task<bool>> write)
    {
        var choice = new ComboBox { Style = SettingsParts.Style("Ag1SettingsComboBox"), ItemsSource = setting.Choices, SelectedItem = setting.Text, IsEnabled = canChange };
        choice.SelectionChanged += (_, _) =>
        {
            if (!_showing && choice.IsEnabled && choice.SelectedItem is string chosen && !string.Equals(chosen, setting.Text, StringComparison.Ordinal))
            {
                Faults.Run(() => SaveAsync(choice, () => write(setting.Key, chosen), () => choice.SelectedItem = setting.Text));
            }
        };
        return choice;
    }

    private ToggleSwitch Switch(LocalSettingRow setting, bool canChange, Func<string, string, Task<bool>> write)
    {
        var toggle = new ToggleSwitch { Style = SettingsParts.Style("Ag1SwitchWithWords"), IsOn = setting.IsOn, OnContent = "On", OffContent = "Off", IsEnabled = canChange };
        toggle.Toggled += (_, _) =>
        {
            if (!_showing && toggle.IsEnabled && toggle.IsOn != setting.IsOn)
            {
                Faults.Run(() => SaveAsync(toggle, () => write(setting.Key, toggle.IsOn ? "on" : "off"), () => toggle.IsOn = setting.IsOn));
            }
        };
        return toggle;
    }

    private async Task SaveAsync(Control control, Func<Task<bool>> save, Action restore)
    {
        control.IsEnabled = false;
        try
        {
            _ = await save().ConfigureAwait(true);
        }
        finally
        {
            _showing = true;
            restore();
            control.IsEnabled = true;
            _showing = false;
        }
    }

    private static TextBox Field(LocalSettingRow setting, bool canChange, Func<Task<bool>> save)
    {
        var field = new TextBox { Style = SettingsParts.Style("Ag1SettingsTextBox"), Text = setting.Text, IsEnabled = canChange, PlaceholderText = setting.Body.Suggested ?? "llama.cpp's own default" };
        if (!string.Equals(setting.Body.Kind, "text", StringComparison.Ordinal))
        {
            Typography.SetNumeralAlignment(field, FontNumeralAlignment.Tabular);
        }

        if (string.Equals(setting.Body.Kind, "text", StringComparison.Ordinal))
        {
            field.FontFamily = (Microsoft.UI.Xaml.Media.FontFamily)Application.Current.Resources["Ag1CodeFont"];
        }

        field.TextChanged += (_, _) => setting.Text = field.Text;
        field.LostFocus += (_, _) => Faults.Run(save);
        field.KeyDown += (_, args) =>
        {
            if (args.Key == Windows.System.VirtualKey.Enter)
            {
                args.Handled = true;
                Faults.Run(save);
            }
            else if (args.Key == Windows.System.VirtualKey.Escape && setting.Edited)
            {
                args.Handled = true;
                setting.Take(setting.Body);
                field.Text = setting.Text;
            }
        };
        return field;
    }
}
