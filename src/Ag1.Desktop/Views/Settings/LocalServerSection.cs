using Ag1.Desktop.Presentation.Pages;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;

namespace Ag1.Desktop.Views.Settings;

/// <summary>
/// Models → Local models' "Chat model server" group (2026-12-13): the switch "Keep the model server running when AG1 closes" with its quiet
/// line, and whose server runs, with "Stop the server" when it is one AG1 started. One panel, rows like every other setting's.
/// </summary>
internal sealed class LocalServerSection
{
    private readonly LocalServerSwitch _model;
    private readonly ToggleSwitch _toggle = new() { Style = SettingsParts.Style("Ag1Switch"), OnContent = string.Empty, OffContent = string.Empty };
    private readonly TextBlock _line = new();
    private readonly TextBlock _state = new() { Style = SettingsParts.Style("Ag1TextInterface"), VerticalAlignment = VerticalAlignment.Center, TextWrapping = TextWrapping.Wrap };
    private readonly Button _stop = new() { Style = SettingsParts.Style("Ag1SettingsButton"), Content = LocalServerSwitch.StopName };
    private readonly TextBlock _note = SettingsParts.Foot(string.Empty);

    public LocalServerSection(LocalServerSwitch model)
    {
        _model = model;
        AutomationProperties.SetAutomationId(_toggle, "localmodels.server.keep");
        AutomationProperties.SetName(_toggle, LocalServerSwitch.Name);
        AutomationProperties.SetAutomationId(_line, "localmodels.server.keep.line");
        AutomationProperties.SetAutomationId(_state, "localmodels.server.state");
        AutomationProperties.SetLiveSetting(_state, Microsoft.UI.Xaml.Automation.Peers.AutomationLiveSetting.Polite);
        AutomationProperties.SetAutomationId(_stop, "localmodels.server.stop");
        AutomationProperties.SetName(_stop, "Stop the chat server AG1 started and free memory");
        AutomationProperties.SetAutomationId(_note, "localmodels.server.note");
        _toggle.IsOn = model.Keep;
        _toggle.Toggled += (_, _) =>
        {
            model.Keep = _toggle.IsOn;
            Show();
        };
        _stop.Click += (_, _) =>
        {
            model.Stop();
            Show();
        };

        var state = new Grid { ColumnSpacing = 16, Padding = new Thickness(0, Theming.LiveAppearance.Sizes.RowPadding + 2, 0, Theming.LiveAppearance.Sizes.RowPadding + 2), MinHeight = 20 + (2 * Theming.LiveAppearance.Sizes.RowPadding) };
        state.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        state.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        state.Children.Add(_state);
        _stop.VerticalAlignment = VerticalAlignment.Center;
        Grid.SetColumn(_stop, 1);
        state.Children.Add(_stop);
        SettingsLayout.Respond(state, _state, _stop, 180);

        View.Children.Add(SettingsParts.Heading("Chat model server"));
        Border frame = SettingsParts.Frame([SettingsParts.Setting(LocalServerSwitch.Name, _line, _toggle), state]);
        AutomationProperties.SetAutomationId(frame, "localmodels.server");
        AutomationProperties.SetName(frame, "Chat model server");
        View.Children.Add(frame);
        View.Children.Add(_note);
        Show();
    }

    /// <summary>The group, for the page to place.</summary>
    public StackPanel View { get; } = new();

    /// <summary>Looks again at whose server runs, as the page is shown.</summary>
    public void Refresh()
    {
        _model.Refresh();
        Show();
    }

    private void Show()
    {
        _toggle.IsOn = _model.Keep;
        _line.Text = _model.Line;
        _state.Text = _model.StateWords;
        _stop.Visibility = _model.CanStop ? Visibility.Visible : Visibility.Collapsed;
        _note.Text = _model.Note;
        _note.Visibility = _model.Note.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
    }
}
