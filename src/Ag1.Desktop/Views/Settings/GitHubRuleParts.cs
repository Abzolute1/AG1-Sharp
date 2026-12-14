using Ag1.Contracts.Ipc;
using Ag1.Desktop.Presentation.Pages;
using Ag1.Domain.GitHub;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;

namespace Ag1.Desktop.Views.Settings;

/// <summary>
/// What Settings → GitHub's folds hold, built only when one is opened: the seven kinds of write, each Allowed, Ask first or Off, and a
/// repository's exceptions for one model or one kind of model, each with its own level and what it means in words.
/// </summary>
internal static class GitHubRuleParts
{
    /// <summary>A repository's fold: its kinds of write for every model, then its exceptions.</summary>
    public static StackPanel Repository(GitHubConnectionViewModel model, string repository)
    {
        ArgumentNullException.ThrowIfNull(model);
        var part = new StackPanel { Spacing = 4, Padding = new Thickness(0, 4, 0, 4) };
        if (model.Access is not { } table)
        {
            return part;
        }

        string id = "github.repo." + repository;
        part.Children.Add(Label("What models may do here under Read and write"));
        part.Children.Add(Classes(
            GitHubTable.ClassesOf(table, repository),
            GitHubTable.Writes(table, repository),
            id + ".class",
            repository,
            (actionClass, setting) => Faults.Run(() => model.SetClassAsync(repository, actionClass, setting, CancellationToken.None))));
        part.Children.Add(Label("Exceptions for one model"));
        part.Children.Add(Exceptions(model, table, repository, id));
        return part;
    }

    /// <summary>The seven kinds of write, each a choice of Allowed, Ask first and Off; read only when they mean nothing at this level.</summary>
    public static StackPanel Classes(GitHubClasses classes, bool meaningful, string automationId, string where, Action<GitHubActionClass, GitHubClassSetting> chosen)
    {
        ArgumentNullException.ThrowIfNull(classes);
        ArgumentNullException.ThrowIfNull(chosen);
        var rows = new StackPanel();
        if (!meaningful)
        {
            rows.Children.Add(Help("These apply when the level is Read and write. Models may not write here now."));
        }

        foreach (GitHubActionClass actionClass in GitHubClasses.Writes)
        {
            string label = GitHubWords.Label(actionClass);
            Button choice = SettingsControls.Dropdown(GitHubTable.SettingWords, Index(classes.Of(actionClass)), index => chosen(actionClass, GitHubTable.Settings[index]), 120, automationId + "." + GitHubClasses.Key(actionClass), label + " in " + where);
            choice.IsEnabled = meaningful;
            rows.Children.Add(Line(label, choice));
        }

        return rows;
    }

    private static StackPanel Exceptions(GitHubConnectionViewModel model, GitHubAccessBody table, string repository, string id)
    {
        var rows = new StackPanel { Spacing = 2 };
        IReadOnlyList<GitHubAccessRuleBody> exceptions = GitHubTable.Exceptions(table, repository);
        if (exceptions.Count == 0)
        {
            rows.Children.Add(Help("Every model has the level above. Add an exception to give one model, or the models on this PC, a level of its own here."));
        }

        foreach (GitHubAccessRuleBody rule in exceptions)
        {
            GitHubModelChoice choice = model.ChoiceOf(rule.Model);
            string ruleId = id + ".model." + rule.Model;
            Button level = SettingsControls.Dropdown(GitHubTable.LevelWords, GitHubTable.LevelIndex(rule.Access), index => Faults.Run(() => model.SetRepositoryAsync(repository, GitHubTable.Levels[index], CancellationToken.None, rule.Model)), 140, ruleId, choice.Name + " in " + repository);
            var remove = new Button { Style = SettingsParts.Style("Ag1SettingsQuiet"), Content = "Remove" };
            AutomationProperties.SetAutomationId(remove, ruleId + ".remove");
            AutomationProperties.SetName(remove, "Remove the exception for " + choice.Name + " in " + repository);
            remove.Click += (_, _) => Faults.Run(() => model.SetRepositoryAsync(repository, null, CancellationToken.None, rule.Model));
            var controls = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 4 };
            controls.Children.Add(level);
            controls.Children.Add(remove);
            Grid row = SettingsParts.Setting(choice.Name, GitHubTable.SummaryOf(table, repository, choice), controls);
            row.Padding = new Thickness(0, 4, 0, 4);
            rows.Children.Add(row);
        }

        rows.Children.Add(Adding(model, table, repository, id));
        return rows;
    }

    /// <summary>"Add an exception": a menu of the kinds and the owner's models without one here, and a model typed by name.</summary>
    private static StackPanel Adding(GitHubConnectionViewModel model, GitHubAccessBody table, string repository, string id)
    {
        var part = new StackPanel { Spacing = 4, Margin = new Thickness(0, 4, 0, 0) };
        var add = new Button { Style = SettingsParts.Style("Ag1SettingsButton"), Content = "Add an exception", HorizontalAlignment = HorizontalAlignment.Left };
        AutomationProperties.SetAutomationId(add, id + ".except");
        AutomationProperties.SetName(add, "Add an exception for one model in " + repository);
        var typed = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, Visibility = Visibility.Collapsed };
        var name = new TextBox { Style = SettingsParts.Style("Ag1SettingsTextBox"), Width = 240, PlaceholderText = "The model's name" };
        AutomationProperties.SetAutomationId(name, id + ".except.name");
        AutomationProperties.SetName(name, "The name of the model the exception is for");
        var keep = new Button { Style = SettingsParts.Style("Ag1SettingsButton"), Content = "Add" };
        AutomationProperties.SetAutomationId(keep, id + ".except.add");
        AutomationProperties.SetName(keep, "Add the exception for the model named");
        keep.Click += (_, _) =>
        {
            if (name.Text.Trim() is { Length: > 0 } named)
            {
                Faults.Run(() => model.SetRepositoryAsync(repository, GitHubTable.EveryLevel(table, repository), CancellationToken.None, named));
            }
        };
        typed.Children.Add(name);
        typed.Children.Add(keep);
        add.Click += (_, _) =>
        {
            var menu = new MenuFlyout { Placement = Microsoft.UI.Xaml.Controls.Primitives.FlyoutPlacementMode.BottomEdgeAlignedLeft };
            foreach (GitHubModelChoice choice in model.ChoicesFor(repository))
            {
                var item = new MenuFlyoutItem { Text = choice.Name };
                AutomationProperties.SetAutomationId(item, id + ".except." + choice.Rule);
                item.Click += (_, _) => Faults.Run(() => model.SetRepositoryAsync(repository, GitHubTable.EveryLevel(table, repository), CancellationToken.None, choice.Rule));
                menu.Items.Add(item);
            }

            var other = new MenuFlyoutItem { Text = "Another model, by its name…" };
            AutomationProperties.SetAutomationId(other, id + ".except.other");
            other.Click += (_, _) =>
            {
                typed.Visibility = Visibility.Visible;
                _ = name.Focus(FocusState.Programmatic);
            };
            menu.Items.Add(other);
            menu.ShowAt(add);
        };
        part.Children.Add(add);
        part.Children.Add(typed);
        return part;
    }

    private static Grid Line(string words, FrameworkElement control)
    {
        var row = new Grid { ColumnSpacing = 16, Padding = new Thickness(0, 3, 0, 3) };
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        row.Children.Add(new TextBlock { Text = words, Style = SettingsParts.Style("Ag1TextInterface"), VerticalAlignment = VerticalAlignment.Center, TextWrapping = TextWrapping.Wrap });
        Grid.SetColumn(control, 1);
        row.Children.Add(control);
        return row;
    }

    private static TextBlock Label(string words) => new() { Text = words, Style = SettingsParts.Style("Ag1SettingsSmallLabel"), Margin = new Thickness(0, 8, 0, 2) };

    private static TextBlock Help(string words) => new() { Text = words, Style = SettingsParts.Style("Ag1SettingsHelp"), TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 0, 0, 4) };

    private static int Index(GitHubClassSetting setting)
    {
        for (int index = 0; index < GitHubTable.Settings.Count; index++)
        {
            if (GitHubTable.Settings[index] == setting)
            {
                return index;
            }
        }

        return 0;
    }
}
