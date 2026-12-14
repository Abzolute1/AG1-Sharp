using Ag1.Desktop.Presentation.Pages;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;

namespace Ag1.Desktop.Views.Settings;

/// <summary>
/// One repository of Settings → GitHub (or one owner's pattern, <c>acme/*</c>): its name with "Private" or "Public" and its description,
/// its level as a menu at the right, one quiet line saying what its settings mean when a rule names it, and a fold with its kinds of
/// write and its exceptions, built only when opened. When the table changes, only what changed in the row is redrawn.
/// </summary>
internal sealed class GitHubRepositoryRow : StackPanel
{
    private readonly GitHubConnectionViewModel _model;
    private readonly string _repository;
    private readonly Grid _head = new() { ColumnSpacing = 16 };
    private readonly TextBlock _summary = new() { Style = SettingsParts.Style("Ag1SettingsHelp"), TextWrapping = TextWrapping.Wrap };
    private readonly GitHubFold _fold;
    private readonly string _kind;
    private Button? _level;
    private int _index = -1;

    public GitHubRepositoryRow(GitHubConnectionViewModel model, string repository, bool? isPrivate, string? description)
    {
        ArgumentNullException.ThrowIfNull(model);
        (_model, _repository) = (model, repository);
        _kind = isPrivate switch
        {
            true => "Private",
            false => "Public",
            null => "Every repository of " + repository[..repository.IndexOf('/', StringComparison.Ordinal)],
        };
        Padding = new Thickness(16, 10, 16, 6);
        Tag = SettingsParts.SettingMark + repository;
        _head.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        _head.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        var words = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
        words.Children.Add(new TextBlock { Text = repository, Style = SettingsParts.Style("Ag1SettingsName"), TextTrimming = TextTrimming.CharacterEllipsis });
        var line = new TextBlock { Style = SettingsParts.Style("Ag1SettingsLine"), TextTrimming = TextTrimming.CharacterEllipsis, TextWrapping = TextWrapping.NoWrap };
        SettingsParts.Dotted(line, [_kind, description ?? string.Empty]);
        words.Children.Add(line);
        _head.Children.Add(words);
        Children.Add(_head);
        _summary.Margin = new Thickness(0, 4, 0, 0);
        AutomationProperties.SetAutomationId(_summary, "github.repo." + repository + ".means");
        Children.Add(_summary);
        _fold = new GitHubFold("Kinds of write and exceptions", "github.repo." + repository + ".more", () => GitHubRuleParts.Repository(_model, _repository));
        Children.Add(_fold);
        Refresh();
    }

    /// <summary>The repository the row shows.</summary>
    public string Repository => _repository;

    /// <summary>Shows the table as it is now: the menu when the level changed, the line, and the fold when open.</summary>
    public void Refresh()
    {
        if (_model.Access is not { } table)
        {
            return;
        }

        int index = GitHubTable.RepositoryIndex(table, _repository);
        if (index != _index)
        {
            if (_level is not null)
            {
                _ = _head.Children.Remove(_level);
            }

            _index = index;
            _level = SettingsControls.Dropdown(GitHubTable.RepositoryWords, index, chosen => Faults.Run(() => _model.SetRepositoryAsync(_repository, chosen == 0 ? null : GitHubTable.Levels[chosen - 1], CancellationToken.None)), 150, "github.repo." + _repository, "What models may do in " + _repository);
            _level.IsEnabled = _model.CanChange;
            Grid.SetColumn(_level, 1);
            _level.VerticalAlignment = VerticalAlignment.Center;
            _head.Children.Add(_level);
        }

        _summary.Text = _model.SummaryOf(_repository);
        _summary.Visibility = _summary.Text.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
        AutomationProperties.SetName(this, _repository + ", " + _kind + ", " + GitHubTable.RepositoryWords[index] + (_summary.Text.Length > 0 ? ". " + _summary.Text : string.Empty));
        _fold.Refresh();
    }
}
