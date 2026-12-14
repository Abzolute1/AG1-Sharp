using System.Collections.Specialized;
using Ag1.Contracts.Ipc;
using Ag1.Desktop.Presentation.Pages;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;

namespace Ag1.Desktop.Views.Settings;

/// <summary>
/// Settings → GitHub → Repositories: one panel with the search, the owners' patterns (<c>acme/*</c>), then each repository as its page of
/// 30 arrives (<see cref="GitHubRepositoryRow"/>), rows appended rather than the list rebuilt; "Show 30 more" and how many are shown
/// under it; and "Add a rule for an owner or a pattern", folded.
/// </summary>
internal sealed class GitHubRepositoriesPart : StackPanel
{
    private readonly StackPanel _patterns = new();
    private readonly Border _between = new() { Style = SettingsParts.Style("Ag1SettingsRule") };
    private readonly StackPanel _rows = new();
    private readonly TextBlock _empty = new() { Style = SettingsParts.Style("Ag1SettingsLine"), Margin = new Thickness(16, 12, 16, 12), TextWrapping = TextWrapping.Wrap };
    private readonly Button _more = new() { Style = SettingsParts.Style("Ag1SettingsQuiet"), Margin = new Thickness(0, 8, 0, 0) };
    private readonly TextBlock _shown = SettingsParts.Foot(string.Empty);
    private readonly TextBlock _limit = SettingsParts.Foot(string.Empty);
    private readonly TextBox _pattern = new() { Style = SettingsParts.Style("Ag1SettingsTextBox"), Width = 220, PlaceholderText = "acme/*" };
    private readonly TextBlock _refused = new() { Style = SettingsParts.Style("Ag1TextInterface"), TextWrapping = TextWrapping.Wrap, Visibility = Visibility.Collapsed };
    private GitHubConnectionViewModel? _model;
    private int _patternLevel = 1;

    public GitHubRepositoriesPart()
    {
        Border search = SettingsControls.Search("Find a repository", words => Faults.Run(() => _model?.SearchAsync(words, CancellationToken.None) ?? Task.CompletedTask), "github.repos.search", out _);
        var panel = new StackPanel();
        panel.Children.Add(new Border { Padding = new Thickness(16, 12, 16, 12), Child = search });
        panel.Children.Add(new Border { Style = SettingsParts.Style("Ag1SettingsRule") });
        panel.Children.Add(_patterns);
        panel.Children.Add(_between);
        panel.Children.Add(_rows);
        panel.Children.Add(_empty);
        Children.Add(SettingsParts.Heading("Repositories"));
        Children.Add(new Border { Style = SettingsParts.Style("Ag1SettingsList"), Child = panel });
        Children.Add(_more);
        Children.Add(_shown);
        Children.Add(_limit);
        Children.Add(new GitHubFold("Add a rule for an owner or a pattern", "github.pattern", Form) { Margin = new Thickness(0, 8, 0, 0) });
        AutomationProperties.SetAutomationId(_more, "github.repos.more");
        AutomationProperties.SetAutomationId(_shown, "github.repos.shown");
        _more.Click += (_, _) => Faults.Run(() => _model?.MoreAsync(CancellationToken.None) ?? Task.CompletedTask);
    }

    /// <summary>Shows <paramref name="model"/>'s repositories, following them as pages arrive.</summary>
    public void Follow(GitHubConnectionViewModel? model)
    {
        if (ReferenceEquals(model, _model))
        {
            return;
        }

        if (_model is { } old)
        {
            old.Repositories.CollectionChanged -= OnRepositories;
        }

        _model = model;
        if (model is not null)
        {
            model.Repositories.CollectionChanged += OnRepositories;
        }

        Rebuild();
    }

    /// <summary>The table changed: the patterns are drawn again, and each row redraws what changed in it.</summary>
    public void Refresh()
    {
        if (_model is not { Access: { } table } model)
        {
            return;
        }

        // A pattern's row is kept while its rule is, so that its open fold stays open as its settings change.
        Dictionary<string, GitHubRepositoryRow> kept = _patterns.Children.OfType<GitHubRepositoryRow>().ToDictionary(static row => row.Repository, StringComparer.OrdinalIgnoreCase);
        _patterns.Children.Clear();
        foreach (string pattern in GitHubTable.Patterns(table))
        {
            if (kept.TryGetValue(pattern, out GitHubRepositoryRow? row))
            {
                row.Refresh();
            }

            Append(_patterns, row ?? new GitHubRepositoryRow(model, pattern, null, null));
        }

        foreach (GitHubRepositoryRow row in _rows.Children.OfType<GitHubRepositoryRow>())
        {
            row.Refresh();
        }

        Paged();
    }

    /// <summary>A page arrived or the search changed: "Show N more", how many are shown, and the empty line.</summary>
    public void Paged()
    {
        if (_model is not { } model)
        {
            return;
        }

        _more.Content = model.MoreWords;
        _more.Visibility = model.MoreWords.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
        _shown.Text = model.ShownWords;
        _shown.Visibility = model.ShownWords.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
        _limit.Text = GitHubAccountWords.Clean(model.Page?.Note, string.Empty);
        _limit.Visibility = _limit.Text.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
        _empty.Text = model.Page is null ? "Reading your repositories…" : model.Query.Length > 0 ? "No repository matches these words." : "This account has no repositories yet.";
        _empty.Visibility = model.Repositories.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        _between.Visibility = _patterns.Children.Count > 0 && model.Repositories.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
    }

    private void OnRepositories(object? sender, NotifyCollectionChangedEventArgs args) => DispatcherQueue.TryEnqueue(() =>
    {
        if (args.Action == NotifyCollectionChangedAction.Add && args.NewItems is { } added && _model is { } model)
        {
            foreach (GitHubRepoBody repository in added.OfType<GitHubRepoBody>())
            {
                Append(_rows, new GitHubRepositoryRow(model, repository.FullName, repository.Private, repository.Description));
            }

            Paged();
        }
        else
        {
            Rebuild();
        }
    });

    private void Rebuild()
    {
        _rows.Children.Clear();
        if (_model is { } model)
        {
            foreach (GitHubRepoBody repository in model.Repositories)
            {
                Append(_rows, new GitHubRepositoryRow(model, repository.FullName, repository.Private, repository.Description));
            }
        }

        Refresh();
        Paged();
    }

    /// <summary>The form of a rule for an owner or a pattern: the pattern, its level, Add, and why a pattern was not kept.</summary>
    private StackPanel Form()
    {
        var form = new StackPanel { Spacing = 8, Padding = new Thickness(0, 4, 0, 8) };
        form.Children.Add(new TextBlock { Text = "An owner and a star covers every repository of that owner, such as acme/*. A repository's own level wins over it.", Style = SettingsParts.Style("Ag1SettingsHelp"), TextWrapping = TextWrapping.Wrap });
        var line = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
        AutomationProperties.SetAutomationId(_pattern, "github.pattern.value");
        AutomationProperties.SetName(_pattern, "An owner and a star, such as acme/*, or one repository");
        line.Children.Add(_pattern);
        line.Children.Add(SettingsControls.Dropdown(GitHubTable.LevelWords, _patternLevel, index => _patternLevel = index, 140, "github.pattern.level", "What models may do there"));
        var add = new Button { Style = SettingsParts.Style("Ag1SettingsButton"), Content = "Add rule" };
        AutomationProperties.SetAutomationId(add, "github.pattern.add");
        AutomationProperties.SetName(add, "Add the rule for the owner or pattern written");
        add.Click += (_, _) => Faults.Run(AddAsync);
        _pattern.KeyDown += (_, args) =>
        {
            if (args.Key == Windows.System.VirtualKey.Enter)
            {
                args.Handled = true;
                Faults.Run(AddAsync);
            }
        };
        line.Children.Add(add);
        form.Children.Add(line);
        AutomationProperties.SetAutomationId(_refused, "github.pattern.refused");
        AutomationProperties.SetLiveSetting(_refused, Microsoft.UI.Xaml.Automation.Peers.AutomationLiveSetting.Polite);
        form.Children.Add(_refused);
        return form;
    }

    private async Task AddAsync()
    {
        if (_model is not { } model)
        {
            return;
        }

        bool kept = await model.AddPatternAsync(_pattern.Text, GitHubTable.Levels[_patternLevel], CancellationToken.None).ConfigureAwait(true);
        _refused.Text = kept ? string.Empty : model.Note;
        _refused.Visibility = kept ? Visibility.Collapsed : Visibility.Visible;
        if (kept)
        {
            _pattern.Text = string.Empty;
        }
    }

    private static void Append(StackPanel panel, UIElement row)
    {
        if (panel.Children.Count > 0)
        {
            panel.Children.Add(new Border { Style = SettingsParts.Style("Ag1SettingsRule") });
        }

        panel.Children.Add(row);
    }
}
