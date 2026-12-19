using System.ComponentModel;
using Ag1.Desktop.Presentation.Pages;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Documents;

namespace Ag1.Desktop.Views.Settings;

/// <summary>
/// "Spend limits" (Models → Usage and cost): what a limit does in one line; per session and per day side by side, each a field in the
/// currency of the limits that saves when it is left or Enter is pressed (empty is no limit, Escape puts it back); the quiet "Saved" or
/// a plain refusal under them; today's spending against the day limit in words. A window that is not the owner's has the fields off and
/// says why.
/// </summary>
internal sealed class SpendLimitsSection
{
    private readonly StackPanel _host;
    private readonly TextBox _session = Field("usage.limit.session");
    private readonly TextBox _day = Field("usage.limit.day");
    private readonly TextBlock _note = new() { Style = SettingsParts.Style("Ag1TextInterface"), TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 12, 0, 0) };
    private readonly TextBlock _today = new() { Style = SettingsParts.Style("Ag1TextInterface"), TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 16, 0, 0) };
    private readonly TextBlock _refusal = new() { Style = SettingsParts.Style("Ag1SettingsLine"), TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 12, 0, 0) };
    private readonly TextBlock _sessionLabel = new() { Style = SettingsParts.Style("Ag1SettingsSmallLabel") };
    private readonly TextBlock _dayLabel = new() { Style = SettingsParts.Style("Ag1SettingsSmallLabel") };
    private UsageViewModel? _model;

    public SpendLimitsSection(StackPanel host)
    {
        _host = host;
        _host.Children.Add(SettingsParts.Heading("Spend limits"));
        _host.Children.Add(new TextBlock
        {
            Text = "AG1 stops new paid requests once recorded costs reach either limit. Requests already in progress can take you over the limit. Calls without a known price do not count.",
            Style = SettingsParts.Style("Ag1SettingsHelp"),
            TextWrapping = TextWrapping.Wrap,
            Margin = new Thickness(0, 12, 0, 16),
        });
        var fields = new Grid { ColumnSpacing = 24, MaxWidth = 560, HorizontalAlignment = HorizontalAlignment.Left };
        fields.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        fields.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        fields.Children.Add(Cell(_sessionLabel, _session, "The most one session may spend, its subagents included. Empty for no limit."));
        StackPanel day = Cell(_dayLabel, _day, "The most every session together may spend in one day. Empty for no limit.");
        Grid.SetColumn(day, 1);
        fields.Children.Add(day);
        _host.Children.Add(fields);
        _host.Children.Add(_refusal);
        _host.Children.Add(_note);
        _host.Children.Add(_today);
        AutomationProperties.SetAutomationId(_note, "usage.note");
        AutomationProperties.SetLiveSetting(_note, Microsoft.UI.Xaml.Automation.Peers.AutomationLiveSetting.Polite);
        AutomationProperties.SetAutomationId(_today, "usage.today");
        AutomationProperties.SetAutomationId(_refusal, "usage.refusal");
        Wire(_session, static (limits, text) => limits.SessionText = text, static limits => limits.SessionText);
        Wire(_day, static (limits, text) => limits.DayText = text, static limits => limits.DayText);
    }

    /// <summary>Follows <paramref name="model"/>'s limits.</summary>
    public void Follow(UsageViewModel model)
    {
        ArgumentNullException.ThrowIfNull(model);
        if (_model is { } old)
        {
            old.PropertyChanged -= OnChanged;
            old.Limits.PropertyChanged -= OnChanged;
        }

        _model = model;
        model.PropertyChanged += OnChanged;
        model.Limits.PropertyChanged += OnChanged;
        Show();
    }

    private static TextBox Field(string automationId)
    {
        var field = new TextBox { Style = SettingsParts.Style("Ag1SettingsTextBox"), PlaceholderText = "No limit", MinWidth = 0, HorizontalAlignment = HorizontalAlignment.Stretch, InputScope = new Microsoft.UI.Xaml.Input.InputScope { Names = { new Microsoft.UI.Xaml.Input.InputScopeName(Microsoft.UI.Xaml.Input.InputScopeNameValue.CurrencyAmount) } } };
        Typography.SetNumeralAlignment(field, FontNumeralAlignment.Tabular);
        AutomationProperties.SetAutomationId(field, automationId);
        return field;
    }

    private static StackPanel Cell(TextBlock label, TextBox field, string help)
    {
        var cell = new StackPanel { MinWidth = 0 };
        cell.Children.Add(label);
        cell.Children.Add(field);
        cell.Children.Add(new TextBlock { Text = help, Style = SettingsParts.Style("Ag1SettingsHelp"), TextWrapping = TextWrapping.Wrap });
        AutomationProperties.SetHelpText(field, help);
        return cell;
    }

    private void Wire(TextBox field, Action<SpendLimits, string> typed, Func<SpendLimits, string> kept)
    {
        field.TextChanged += (_, _) =>
        {
            if (_model is { } model)
            {
                typed(model.Limits, field.Text);
            }
        };
        field.LostFocus += (_, _) => Save();
        field.KeyDown += (_, args) =>
        {
            if (args.Key == Windows.System.VirtualKey.Enter)
            {
                args.Handled = true;
                Save();
            }
            else if (args.Key == Windows.System.VirtualKey.Escape && _model is { Limits.Body: { } held } model)
            {
                args.Handled = true;
                model.Limits.Take(held);
                field.Text = kept(model.Limits);
            }
        };
    }

    private void Save()
    {
        if (_model is { } model)
        {
            Faults.Run(() => model.WriteLimitsAsync(CancellationToken.None));
        }
    }

    private void OnChanged(object? sender, PropertyChangedEventArgs args) => _host.DispatcherQueue.TryEnqueue(Show);

    private void Show()
    {
        if (_model is not { } model)
        {
            return;
        }

        SpendLimits limits = model.Limits;
        _sessionLabel.Text = "Per session, in " + limits.CurrencyWords;
        _dayLabel.Text = "Per day, in " + limits.CurrencyWords;
        AutomationProperties.SetName(_session, "Spend limit per session, in " + limits.CurrencyWords);
        AutomationProperties.SetName(_day, "Spend limit per day, in " + limits.CurrencyWords);
        _session.IsEnabled = _day.IsEnabled = model.CanChange;

        // A field being typed in keeps what is typed; the other shows what the Host holds.
        if (_session.FocusState == FocusState.Unfocused && !string.Equals(_session.Text, limits.SessionText, StringComparison.Ordinal))
        {
            _session.Text = limits.SessionText;
        }

        if (_day.FocusState == FocusState.Unfocused && !string.Equals(_day.Text, limits.DayText, StringComparison.Ordinal))
        {
            _day.Text = limits.DayText;
        }

        _refusal.Text = model.Refusal;
        _refusal.Visibility = model.Refusal.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
        _note.Text = model.Note;
        _note.Visibility = model.HasNote ? Visibility.Visible : Visibility.Collapsed;
        _today.Text = limits.Today;
        _today.Visibility = limits.Today.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
    }
}
