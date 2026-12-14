using System.ComponentModel;
using Ag1.Desktop.Presentation.Pages;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Documents;

namespace Ag1.Desktop.Views.Settings;

/// <summary>
/// "Download llama.cpp", opened in place above the backends: the tested build or GitHub's newest as a segmented choice (GitHub is asked
/// only when the newest is chosen), then the plan in one frame (the build and what it runs on, whether it is tested, the one-line reason
/// for that flavour, the files and their size) with Download at its right; nothing is fetched until it is pressed. Under it, what a
/// download never changes.
/// </summary>
internal sealed class LlamaPlanSection
{
    private readonly StackPanel _host;
    private readonly Action _opened;
    private LlamaPlanner? _planner;
    private bool _canChange;

    public LlamaPlanSection(StackPanel host, Action opened)
    {
        (_host, _opened) = (host, opened);
    }

    /// <summary>Follows <paramref name="page"/>'s planner.</summary>
    public void Follow(BackendsViewModel page)
    {
        ArgumentNullException.ThrowIfNull(page);
        if (_planner is { } old)
        {
            old.PropertyChanged -= OnChanged;
        }

        (_planner, _canChange) = (page.Planner, page.CanChange);
        _planner.PropertyChanged += OnChanged;
        Show();
    }

    private void OnChanged(object? sender, PropertyChangedEventArgs args) => _host.DispatcherQueue.TryEnqueue(() =>
    {
        Show();
        if (string.Equals(args.PropertyName, nameof(LlamaPlanner.IsOpen), StringComparison.Ordinal))
        {
            _opened();
        }
    });

    private void Show()
    {
        _host.Children.Clear();
        if (_planner is not { IsOpen: true } planner)
        {
            return;
        }

        _host.Children.Add(SettingsParts.Heading("Download llama.cpp", first: true));
        _host.Children.Add(new TextBlock
        {
            Text = "The build for this PC, from llama.cpp's own releases on GitHub. It is checked against its published checksum and unpacked into a new backend.",
            Style = SettingsParts.Style("Ag1SettingsHelp"),
            TextWrapping = TextWrapping.Wrap,
            Margin = new Thickness(0, 12, 0, 12),
        });
        _host.Children.Add(Choice(planner));
        if (planner.IsReading)
        {
            _host.Children.Add(SettingsStates.Loading(planner.Latest ? "Asking GitHub for its newest build…" : "Working out the build for this PC…"));
        }
        else if (planner.Plan is not null)
        {
            Border frame = SettingsParts.Frame([Plan(planner)]);
            AutomationProperties.SetAutomationId(frame, "backends.plan");
            AutomationProperties.SetName(frame, "What would be downloaded");
            _host.Children.Add(frame);
        }

        if (planner.HasProblem)
        {
            var problem = new TextBlock { Text = planner.Problem, Style = SettingsParts.Style("Ag1TextInterface"), TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 12, 0, 0) };
            AutomationProperties.SetAutomationId(problem, "backends.plan.problem");
            AutomationProperties.SetLiveSetting(problem, Microsoft.UI.Xaml.Automation.Peers.AutomationLiveSetting.Assertive);
            _host.Children.Add(problem);
        }

        _host.Children.Add(new TextBlock { Text = LlamaPlanner.Promise, Style = SettingsParts.Style("Ag1SettingsHelp"), TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 8, 0, 0) });
    }

    /// <summary>The tested build or GitHub's newest.</summary>
    private ContentControl Choice(LlamaPlanner planner)
    {
        var choices = new RadioButtons { MaxColumns = 2 };
        SettingsParts.Even(choices);
        var tested = new RadioButton { Content = "Tested build", Style = SettingsParts.Style("Ag1ChoiceRadio"), IsChecked = !planner.Latest, IsEnabled = _canChange };
        var latest = new RadioButton { Content = "Newest on GitHub", Style = SettingsParts.Style("Ag1ChoiceRadio"), IsChecked = planner.Latest, IsEnabled = _canChange };
        AutomationProperties.SetAutomationId(tested, "backends.plan.tested");
        AutomationProperties.SetAutomationId(latest, "backends.plan.latest");
        AutomationProperties.SetHelpText(latest, "Looks up GitHub's newest build; it is not yet tested with this release.");
        // Only a change of choice reads a plan: the choice is made anew each time the section is drawn.
        tested.Checked += (_, _) =>
        {
            if (planner.Latest)
            {
                Faults.Run(() => planner.ChooseAsync(latest: false, CancellationToken.None));
            }
        };
        latest.Checked += (_, _) =>
        {
            if (!planner.Latest)
            {
                Faults.Run(() => planner.ChooseAsync(latest: true, CancellationToken.None));
            }
        };
        choices.Items.Add(tested);
        choices.Items.Add(latest);
        AutomationProperties.SetName(choices, "Which build");
        return new ContentControl { Content = new Border { Style = SettingsParts.Style("Ag1SegmentFrame"), Child = choices }, IsTabStop = false, Margin = new Thickness(0, 0, 0, 0) };
    }

    /// <summary>The plan as one row: what, why and which files at the left; the size and Download at the right.</summary>
    private Grid Plan(LlamaPlanner planner)
    {
        var row = new Grid { ColumnSpacing = 16, Padding = new Thickness(16, 16, 12, 16) };
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        var words = new StackPanel { Spacing = 2 };
        var build = new TextBlock { Text = planner.Build, Style = SettingsParts.Style("Ag1SettingsName") };
        AutomationProperties.SetAutomationId(build, "backends.plan.build");
        words.Children.Add(build);
        words.Children.Add(new TextBlock { Text = planner.Tested, Style = SettingsParts.Style("Ag1SettingsLine"), TextWrapping = TextWrapping.Wrap });
        var reason = new TextBlock { Text = planner.Reason, Style = SettingsParts.Style("Ag1TextInterface"), TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 8, 0, 4) };
        AutomationProperties.SetAutomationId(reason, "backends.plan.reason");
        words.Children.Add(reason);
        foreach (string file in planner.Files)
        {
            words.Children.Add(new TextBlock { Text = file, Style = SettingsParts.Style("Ag1TextCode"), Foreground = SettingsParts.Brush("Ag1MutedForegroundBrush"), TextWrapping = TextWrapping.Wrap, IsTextSelectionEnabled = true });
        }

        row.Children.Add(words);
        var end = new StackPanel { Spacing = 8, HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Top };
        var download = new Button { Style = SettingsParts.Style("Ag1SettingsButton"), Content = "Download", IsEnabled = _canChange && !planner.IsStarting, HorizontalAlignment = HorizontalAlignment.Right };
        AutomationProperties.SetAutomationId(download, "backends.plan.download");
        AutomationProperties.SetName(download, "Download " + planner.Build + ", " + planner.Size);
        download.Click += (_, _) => Faults.Run(() => planner.DownloadAsync(CancellationToken.None));
        end.Children.Add(download);
        var size = new TextBlock { Text = planner.Size, Style = SettingsParts.Style("Ag1SettingsLine"), HorizontalAlignment = HorizontalAlignment.Right };
        Typography.SetNumeralAlignment(size, FontNumeralAlignment.Tabular);
        end.Children.Add(size);
        Grid.SetColumn(end, 1);
        row.Children.Add(end);
        return row;
    }
}
