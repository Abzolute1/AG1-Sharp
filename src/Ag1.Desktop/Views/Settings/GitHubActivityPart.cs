using System.ComponentModel;
using System.Globalization;
using Ag1.Desktop.Presentation.Pages;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;

namespace Ag1.Desktop.Views.Settings;

/// <summary>
/// Settings → GitHub → Recent activity: each thing a model did, newest first (what it did, then where, by which model and how it ended,
/// when at the right, and "Open on GitHub" when GitHub has a page for it); "Show all" and Clear, which asks in place first.
/// </summary>
internal sealed class GitHubActivityPart : StackPanel
{
    private readonly StackPanel _rows = new();
    private readonly TextBlock _count = SettingsParts.Foot(string.Empty);
    private readonly StackPanel _actions = new() { Orientation = Orientation.Horizontal, Spacing = 8, Margin = new Thickness(0, 8, 0, 0) };
    private readonly Button _all = new() { Style = SettingsParts.Style("Ag1SettingsQuiet"), Content = "Show all" };
    private readonly Button _clear = new() { Style = SettingsParts.Style("Ag1SettingsQuiet"), Content = "Clear" };
    private readonly StackPanel _confirm = new() { Spacing = 8, Margin = new Thickness(0, 8, 0, 0) };
    private GitHubConnectionViewModel? _model;
    private bool _pending;

    public GitHubActivityPart()
    {
        Children.Add(SettingsParts.Heading("Recent activity"));
        Children.Add(new Border { Style = SettingsParts.Style("Ag1SettingsList"), Child = _rows });
        Children.Add(_count);
        Children.Add(_actions);
        Children.Add(_confirm);
        _actions.Children.Add(_all);
        _actions.Children.Add(_clear);
        AutomationProperties.SetAutomationId(_count, "github.activity.count");
        AutomationProperties.SetAutomationId(_all, "github.activity.all");
        AutomationProperties.SetName(_all, "Show all the recent activity");
        AutomationProperties.SetAutomationId(_clear, "github.activity.clear");
        AutomationProperties.SetName(_clear, "Clear the record of what models did on GitHub; asks first");
        _all.Click += (_, _) => Faults.Run(() => _model?.Activity.ShowAllAsync(CancellationToken.None) ?? Task.CompletedTask);
        _clear.Click += (_, _) => _model?.Activity.AskClear();
        Confirmation();
    }

    /// <summary>Shows <paramref name="model"/>'s activity, following it.</summary>
    public void Follow(GitHubConnectionViewModel? model)
    {
        if (ReferenceEquals(model, _model))
        {
            return;
        }

        if (_model is { } old)
        {
            old.Activity.PropertyChanged -= OnChanged;
        }

        _model = model;
        if (model is not null)
        {
            model.Activity.PropertyChanged += OnChanged;
        }

        Show();
    }

    private void OnChanged(object? sender, PropertyChangedEventArgs args)
    {
        if (_pending)
        {
            return;
        }

        _pending = true;
        _ = DispatcherQueue.TryEnqueue(() =>
        {
            _pending = false;
            Show();
        });
    }

    private void Show()
    {
        _rows.Children.Clear();
        if (_model is not { } model)
        {
            return;
        }

        GitHubActivityViewModel activity = model.Activity;
        foreach (GitHubActivityRow row in activity.Rows)
        {
            if (_rows.Children.Count > 0)
            {
                _rows.Children.Add(new Border { Style = SettingsParts.Style("Ag1SettingsRule") });
            }

            _rows.Children.Add(Row(model, row, _rows.Children.Count));
        }

        if (activity.Rows.Count == 0)
        {
            _rows.Children.Add(new TextBlock { Text = activity.Read ? "No model has used GitHub yet." : "Reading the recent activity…", Style = SettingsParts.Style("Ag1SettingsLine"), Margin = new Thickness(16, 12, 16, 12) });
        }

        _count.Text = activity.CountLine;
        _count.Visibility = activity.Total > 0 ? Visibility.Visible : Visibility.Collapsed;
        _all.Visibility = activity.CanShowAll ? Visibility.Visible : Visibility.Collapsed;
        _clear.Visibility = activity.CanClear && !activity.ConfirmingClear ? Visibility.Visible : Visibility.Collapsed;
        _actions.Visibility = _all.Visibility == Visibility.Visible || _clear.Visibility == Visibility.Visible ? Visibility.Visible : Visibility.Collapsed;
        _confirm.Visibility = activity.ConfirmingClear ? Visibility.Visible : Visibility.Collapsed;
    }

    private static Grid Row(GitHubConnectionViewModel model, GitHubActivityRow row, int index)
    {
        var grid = new Grid { ColumnSpacing = 16, Padding = new Thickness(16, 8, 16, 8) };
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        var words = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
        words.Children.Add(new TextBlock { Text = row.What, Style = SettingsParts.Style("Ag1SettingsName"), TextWrapping = TextWrapping.Wrap });
        var line = new TextBlock { Style = SettingsParts.Style("Ag1SettingsLine"), TextWrapping = TextWrapping.Wrap };
        SettingsParts.Dotted(line, [row.Repository, row.Model, row.Result]);
        words.Children.Add(line);
        grid.Children.Add(words);
        var end = new StackPanel { HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Center };
        end.Children.Add(new TextBlock { Text = row.When, Style = SettingsParts.Style("Ag1SettingsLine"), HorizontalAlignment = HorizontalAlignment.Right });
        string id = "github.activity." + index.ToString(CultureInfo.InvariantCulture);
        if (row.Link is { } link)
        {
            var open = new Button { Style = SettingsParts.Style("Ag1SettingsQuiet"), Content = "Open on GitHub", Margin = new Thickness(0, 0, -SettingsParts.QuietInset, 0) };
            AutomationProperties.SetAutomationId(open, id + ".open");
            AutomationProperties.SetName(open, "Open on GitHub: " + row.What + " in " + row.Repository);
            open.Click += (_, _) => _ = model.Open(link.AbsoluteUri);
            end.Children.Add(open);
        }

        Grid.SetColumn(end, 1);
        grid.Children.Add(end);
        AutomationProperties.SetAutomationId(grid, id);
        AutomationProperties.SetName(grid, row.AccessibleName);
        return grid;
    }

    /// <summary>Clear's confirmation, in place: what it does, then Clear and Keep it.</summary>
    private void Confirmation()
    {
        _confirm.Children.Add(new TextBlock { Text = GitHubActivityViewModel.ClearQuestion, Style = SettingsParts.Style("Ag1TextInterface"), TextWrapping = TextWrapping.Wrap });
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
        var yes = new Button { Style = SettingsParts.Style("Ag1SettingsButton"), Content = "Clear the record" };
        var no = new Button { Style = SettingsParts.Style("Ag1SettingsQuiet"), Content = "Keep it" };
        AutomationProperties.SetAutomationId(yes, "github.activity.clear.yes");
        AutomationProperties.SetName(yes, "Clear the record of what models did on GitHub");
        AutomationProperties.SetAutomationId(no, "github.activity.clear.no");
        AutomationProperties.SetName(no, "Keep the record");
        yes.Click += (_, _) => Faults.Run(() => _model?.Activity.ClearAsync(CancellationToken.None) ?? Task.CompletedTask);
        no.Click += (_, _) => _model?.Activity.Keep();
        buttons.Children.Add(yes);
        buttons.Children.Add(no);
        _confirm.Children.Add(buttons);
        _confirm.Visibility = Visibility.Collapsed;
    }
}
