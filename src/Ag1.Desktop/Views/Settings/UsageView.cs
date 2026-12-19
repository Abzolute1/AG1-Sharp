using System.ComponentModel;
using Ag1.Desktop.Presentation.Pages;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Documents;

namespace Ag1.Desktop.Views.Settings;

/// <summary>
/// Models → Usage and cost: the lead; Today, This week or This month as a segmented choice with the days it counts; the period's cost,
/// large and exact, with its figures in one frame and a plain line for whatever is not a plain amount; "By model" and "By session"
/// tables; "Spend limits" with a field per limit that saves when left or on Enter and today's spending against the day limit in words.
/// No chart: the figures are the point. Loading, empty, failed and offline each have their own state; a window that is not the owner's
/// sees the limits and is told why it cannot change them.
/// </summary>
internal sealed class UsageView : UserControl, ISettingsTopicView
{
    private readonly StackPanel _page = new();
    private readonly StackPanel _periods = new() { Orientation = Orientation.Horizontal };
    private readonly TextBlock _days = new() { Style = SettingsParts.Style("Ag1SettingsLine"), VerticalAlignment = VerticalAlignment.Center };
    private readonly StackPanel _figures = new();
    private readonly StackPanel _limits = new();
    private readonly SpendLimitsSection _limitsSection;
    private ShellContext? _context;
    private UsageViewModel? _model;
    private bool _choosing;

    public UsageView()
    {
        _limitsSection = new SpendLimitsSection(_limits);
        _page.Children.Add(SettingsParts.Lead("Review requests and estimated costs on this PC using each provider’s published prices."));
        StackPanel choice = Pair(20);
        foreach ((string words, UsagePeriod period, string id) in new[] { ("Today", UsagePeriod.Today, "today"), ("This week", UsagePeriod.Week, "week"), ("This month", UsagePeriod.Month, "month") })
        {
            var item = new RadioButton { Content = words, Style = SettingsParts.Style("Ag1ChoiceRadio"), Tag = period, GroupName = "usage.period" };
            AutomationProperties.SetAutomationId(item, "usage.period." + id);
            item.Checked += (_, _) => Choose(period);
            item.KeyDown += SettingsLayout.OnSegmentKey;
            _periods.Children.Add(item);
        }

        AutomationProperties.SetName(_periods, "Which days to count");
        SettingsParts.Even(_periods);
        choice.Children.Add(new Border { Style = SettingsParts.Style("Ag1SegmentFrame"), Child = _periods, HorizontalAlignment = HorizontalAlignment.Left });
        AutomationProperties.SetAutomationId(_days, "usage.days");
        choice.Children.Add(_days);
        _page.Children.Add(choice);
        _page.Children.Add(_figures);
        _page.Children.Add(_limits);
        Content = _page;
    }

    public FrameworkElement View => this;

    public UIElement? TitleActions => null;

    public bool NeedsHost => true;

    public void Attach(ShellContext context)
    {
        ArgumentNullException.ThrowIfNull(context);
        _context = context;
        context.Shell.PropertyChanged += (_, args) =>
        {
            if (string.Equals(args.PropertyName, nameof(Presentation.Shell.ShellViewModel.Settings), StringComparison.Ordinal))
            {
                Follow();
            }
        };
        Follow();
    }

    public Task ShowAsync(string page)
    {
        Follow();
        if (_model is not { } model)
        {
            return Task.CompletedTask;
        }

        model.IsShown = true;
        return model.LoadAsync(CancellationToken.None);
    }

    public void Left()
    {
        if (_model is { } model)
        {
            model.IsShown = false;
            model.ClearNote();
        }
    }

    private void Follow()
    {
        UsageViewModel? wanted = _context?.Shell.Settings?.Page(static (calls, ui) => new UsageViewModel(calls, ui));
        if (ReferenceEquals(wanted, _model))
        {
            return;
        }

        if (_model is { } old)
        {
            old.PropertyChanged -= OnModelChanged;
        }

        _model = wanted;
        if (wanted is not null)
        {
            wanted.PropertyChanged += OnModelChanged;
            _limitsSection.Follow(wanted);
        }

        ShowAll();
    }

    private void Choose(UsagePeriod period)
    {
        if (!_choosing && _model is { } model && model.Period != period)
        {
            Faults.Run(() => model.ChooseAsync(period, CancellationToken.None));
        }
    }

    private void OnModelChanged(object? sender, PropertyChangedEventArgs args) => DispatcherQueue.TryEnqueue(() =>
    {
        if (args.PropertyName is nameof(UsageViewModel.State) or nameof(UsageViewModel.Total) or nameof(UsageViewModel.Period) or nameof(UsageViewModel.ShowsAllSessions))
        {
            ShowAll();
        }
    });

    private void ShowAll()
    {
        if (_model is not { } model)
        {
            return;
        }

        _choosing = true;
        ((RadioButton)_periods.Children[(int)model.Period]).IsChecked = true;

        _choosing = false;
        _days.Text = model.PeriodWords;
        _figures.Children.Clear();
        _limits.Visibility = model.IsReady || model.IsEmpty ? Visibility.Visible : Visibility.Collapsed;
        if (model.IsLoading)
        {
            _figures.Children.Add(SettingsStates.Loading("Reading what your requests used…"));
        }
        else if (model.IsFailed)
        {
            _figures.Children.Add(SettingsStates.Failed(model.Problem, () => Faults.Run(() => model.LoadAsync(CancellationToken.None))));
        }
        else if (model.IsEmpty)
        {
            _figures.Children.Add(SettingsStates.Empty(
                model.EmptyName,
                "Usage shows here as soon as a session asks a model, in the cloud or on this PC: the requests, the tokens and, where the price is known, the cost. The spend limits below hold either way.",
                "usage.empty",
                SettingsSection.Of("models.usage")!.Icon));
        }
        else
        {
            ShowFigures(model);
        }
    }

    private static StackPanel Pair(double top)
    {
        var pair = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 16, Margin = new Thickness(0, top, 0, 0) };
        pair.SizeChanged += (_, args) =>
        {
            bool stacked = args.NewSize.Width < 576;
            pair.Orientation = stacked ? Orientation.Vertical : Orientation.Horizontal;
            pair.Spacing = stacked ? 6 : 16;
        };
        return pair;
    }

    private void ShowFigures(UsageViewModel model)
    {
        StackPanel cost = Pair(24);
        var amount = new TextBlock { Text = model.Cost, TextWrapping = TextWrapping.Wrap, Style = SettingsParts.Style("Ag1TextName"), FontSize = 24, VerticalAlignment = VerticalAlignment.Bottom };
        Typography.SetNumeralAlignment(amount, FontNumeralAlignment.Tabular);
        AutomationProperties.SetAutomationId(amount, "usage.cost");
        AutomationProperties.SetName(amount, "Cost: " + (model.Total is { } total ? UsageFigures.CostSpoken(total) : model.Cost));
        cost.Children.Add(amount);
        if (model.CostNote.Length > 0)
        {
            cost.Children.Add(new TextBlock { Text = model.CostNote, Style = SettingsParts.Style("Ag1SettingsLine"), VerticalAlignment = VerticalAlignment.Bottom, Margin = new Thickness(0, 0, 0, 4) });
        }

        _figures.Children.Add(cost);
        _figures.Children.Add(Strip(model));
        if (model.Summary.Length > 0)
        {
            var summary = new TextBlock { Text = model.Summary, Style = SettingsParts.Style("Ag1SettingsHelp"), TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0) };
            AutomationProperties.SetAutomationId(summary, "usage.summary");
            _figures.Children.Add(summary);
        }

        _figures.Children.Add(new Disclosure("How this is counted", model.Notes, "usage.how", model.ShowsHow, open => model.ShowsHow = open));

        _figures.Children.Add(SettingsParts.Heading("By model"));
        _figures.Children.Add(UsageTable.Make(model.Models, "usage.models", "Usage by model"));
        _figures.Children.Add(SettingsParts.Heading("By session"));
        _figures.Children.Add(new TextBlock { Text = "A session's cost includes its subagents'. Their own figures sit under it.", Style = SettingsParts.Style("Ag1SettingsHelp"), TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 12, 0, 0) });
        List<UsageLine> sessions = Shown(model);
        _figures.Children.Add(UsageTable.Make(sessions, "usage.sessions", "Usage by session"));
        if (model.SessionCount > UsageViewModel.SessionsShown)
        {
            var all = new Button { Style = SettingsParts.Style("Ag1SettingsQuiet"), Content = model.ShowsAllSessions ? "Show fewer sessions" : "Show every session (" + model.SessionCount.ToString(System.Globalization.CultureInfo.InvariantCulture) + ")", Margin = new Thickness(0, 8, 0, 0) };
            AutomationProperties.SetAutomationId(all, "usage.sessions.all");
            all.Click += (_, _) => model.ShowsAllSessions = !model.ShowsAllSessions;
            _figures.Children.Add(all);
        }
    }

    /// <summary>The sessions shown: every one, or the first few with their parts.</summary>
    private static List<UsageLine> Shown(UsageViewModel model)
    {
        var shown = new List<UsageLine>();
        int sessions = 0;
        foreach (UsageLine line in model.Sessions)
        {
            if (!line.IsPart && ++sessions > UsageViewModel.SessionsShown && !model.ShowsAllSessions)
            {
                break;
            }

            shown.Add(line);
        }

        return shown;
    }

    /// <summary>The period's figures in one frame, each a quiet label over its exact count.</summary>
    private static Border Strip(UsageViewModel model)
    {
        var strip = new Grid { RowSpacing = 12, ColumnSpacing = 8 };
        int column = 0;
        foreach ((string label, string value) in model.Figures)
        {
            var cell = new StackPanel { Spacing = 2 };
            cell.Children.Add(new TextBlock { Text = label, Style = SettingsParts.Style("Ag1TextHelp"), Foreground = SettingsParts.Brush("Ag1SubtleForegroundBrush"), TextWrapping = TextWrapping.Wrap });
            var figure = new TextBlock { Text = value, Style = SettingsParts.Style("Ag1TextInterface"), FontSize = 15, TextWrapping = TextWrapping.Wrap };
            Typography.SetNumeralAlignment(figure, FontNumeralAlignment.Tabular);
            cell.Children.Add(figure);
            AutomationProperties.SetName(cell, label + ": " + value);
            AutomationProperties.SetAutomationId(cell, "usage.figure." + column.ToString(System.Globalization.CultureInfo.InvariantCulture));
            column++;
            strip.Children.Add(cell);
        }

        UsageTable.Arrange(strip, summary: true);
        Border frame = SettingsParts.Frame([strip]);
        frame.Margin = new Thickness(0, 16, 0, 8);
        return frame;
    }
}
